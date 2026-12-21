// MX vs ATV Unleashed (PC, 2006): the soundtrack. The songs of the game's jukebox in the player's own install (data\Aud.pak) go into the
// client's music pool as the Unleashed soundtrack: <Mods/Music>/MX vs ATV Unleashed/<Artist> - <Title>.ogg (ReflexGameMusic: staging,
// publish, the rules for a folder made before), played by OPTIONS > AUDIO > SOUNDTRACK (ALL SONGS, UNLEASHED SONGS ONLY) with the NOW
// PLAYING pop-up and SKIP SONG. Reverse engineering: open-unleashed _re/notes/audio.md ("Files": Aud.pak .wav, "music.pb").
//   the list   Data\Aud\Music\music.pb (the game's INI): [Artists] Artist%d, [Songs] NumberOfSongs, [Song %d] Filename (Music\<stem>, resolved
//              as every Aud name: Data\Aud\ + name + .wav), Title, Artist (an index into [Artists]). All capitals in the file: shown in
//              title case ("AUTHORITY ZERO" -> "Authority Zero"). The menu themes (MXvsATV_UI*, KOTTONMOUTH_UI, PJ_UI) are not in the list:
//              left out. The retail PC game lists 20 songs.
//   a song     Data\Aud\Music\<stem>.wav: a RIFF/WAVE whose fmt chunk says WAVE_FORMAT_ADPCM with PCM16 rates (44.1 kHz stereo), but whose
//              data is one headerless 4-bit IMA / DVI ADPCM stream (predictor 0, step index 0 at the start, standard tables, low nibble
//              first; stereo: one frame per byte, low nibble left, high nibble right): the same coding as the engine recordings
//              (UnleashedEngineSounds), decoded here to PCM16 keeping both channels. Duration = data bytes x 2 / channels / rate.
//   encoding   Unity can't play the ADPCM, and PCM would take about 4 x the pak's 175 MB: each song is decoded to a temporary PCM16 WAVE
//              and encoded once by the client's ffmpeg to Ogg Vorbis (libvorbis, quality 6, about 190 kbps; an ffmpeg without libvorbis:
//              MP3 with libmp3lame), the title, artist, album and year as tags. Every file made is decoded again with no error and (Ogg)
//              holds the song's length to the sample block (AliveMusic's checks and ffmpeg runner).
// Pure C# (System only).
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using Reflex.Port.Content.AliveImport;
using Reflex.Port.Content.UntamedImport;

namespace Reflex.Port.Content.UnleashedImport
{
    /// A song of the jukebox (music.pb).
    public sealed class UnleashedSong
    {
        /// The pak entry; the artist and title shown; its rate, channels and ADPCM data bytes (from its header).
        public string entry, artist, title;
        public int rate, channels; public long dataBytes;
        public string Label => artist + " - " + title;
        /// Frames (samples per channel): two 4-bit codes per byte.
        public long Frames => channels > 0 ? dataBytes * 2 / channels : 0;
        public double Seconds => rate > 0 ? Frames / (double)rate : 0;
    }

    /// The soundtrack found in the player's Aud.pak.
    public sealed class UnleashedMusicSource
    {
        public readonly List<UnleashedSong> songs = new List<UnleashedSong>();
        /// Why it can't be imported (null: it can).
        public string problem;
        /// The soundtrack's folder in Mods/Music as it is now (RefreshStatus; never null).
        public ReflexGameMusicStatus status = new ReflexGameMusicStatus();
        public bool Ok => problem == null && songs.Count > 0;
        public bool Complete => status.imported != null && status.present == songs.Count;
        public double TotalSeconds => songs.Sum(s => s.Seconds);
        /// About what the songs take as Ogg Vorbis (quality 6: about 190 kbps).
        public long MusicBytes => (long)(TotalSeconds * 190000 / 8) + 4096;
    }

    public static class UnleashedMusic
    {
        public const string ImporterVersion = "unleashed-music/1";
        public const string ListEntry = @"Data\Aud\Music\music.pb";
        const string Year = "2005";
        const string VorbisQuality = "6", Mp3Quality = "2";

        // ------------------------------------------------------------------------------------------------ the scan

        /// The jukebox of the player's Aud.pak (data: the Unleashed data folder, or the install folder holding "data"). Hashes the songs
        /// imported before (musicFolder: Mods/Music, null skips that): on a worker thread. Throws when Aud.pak can't be opened.
        public static UnleashedMusicSource Find(string data, string musicFolder, CancellationToken cancel = default)
        {
            using (var pak = UnleashedEngineSounds.OpenAud(data))
            {
                var src = Find(pak, cancel);
                RefreshStatus(src, musicFolder);
                return src;
            }
        }

        public static UnleashedMusicSource Find(UnPak pak, CancellationToken cancel = default)
        {
            var src = new UnleashedMusicSource();
            var list = pak.Find(ListEntry);
            if (list == null) { src.problem = "No soundtrack list (" + ListEntry + ") in " + UnleashedEngineSounds.PakName; return src; }
            var b = pak.Read(list);
            var ini = UnleashedEngineSounds.Ini.Parse(UnPak.Latin1(b, 0, b.Length));
            int n = ini.Int("Songs", "NumberOfSongs", 0);
            var missing = new List<string>();
            for (int i = 1; i <= Math.Min(n, 200); i++)
            {
                cancel.ThrowIfCancellationRequested();
                string sec = "Song " + i.ToString(CultureInfo.InvariantCulture), file = Clean(ini.Get(sec, "Filename"));
                if (string.IsNullOrEmpty(file)) continue;
                string entry = UnleashedEngineSounds.Resolve(file);
                var e = pak.Find(entry);
                string artist = TitleCase(Clean(ini.Get("Artists", "Artist" + ini.Int(sec, "Artist", 0).ToString(CultureInfo.InvariantCulture))));
                string title = TitleCase(Clean(ini.Get(sec, "Title")));
                if (string.IsNullOrEmpty(title)) title = file.Substring(file.LastIndexOf('\\') + 1).Replace('_', ' ');
                if (string.IsNullOrEmpty(artist)) artist = "Unknown Artist";
                if (e == null) { missing.Add(title); continue; }
                var head = ReadHead(pak, e);
                var (rate, ch, bytes) = UnleashedEngineSounds.Header(head);
                if (rate <= 0 || ch < 1 || ch > 2 || bytes <= 0) { missing.Add(title + " (not a sound file)"); continue; }
                // (Header clamps the data to what the head holds: the real size is the entry's, less the header)
                long data = Math.Min(DeclaredData(head), e.Size - DataOffset(head));
                src.songs.Add(new UnleashedSong { entry = e.Name, artist = artist, title = title, rate = rate, channels = ch, dataBytes = data });
            }
            if (src.songs.Count == 0) src.problem = n == 0 ? "The soundtrack list names no songs" : "None of the soundtrack's songs is in " + UnleashedEngineSounds.PakName;
            else if (missing.Count > 0) src.problem = "Missing from " + UnleashedEngineSounds.PakName + ": " + string.Join(", ", missing.Take(4)) + (missing.Count > 4 ? " and " + (missing.Count - 4) + " more" : "");
            // two songs under one file name (they'd overwrite each other): told apart by a number
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var s in src.songs)
            {
                string t = s.title; int k = 2;
                while (!seen.Add(ReflexGameMusic.SongFileName(s.artist, s.title, ""))) s.title = t + " (" + (k++).ToString(CultureInfo.InvariantCulture) + ")";
            }
            return src;
        }

        public static void RefreshStatus(UnleashedMusicSource src, string musicFolder)
        {
            if (src != null) src.status = ReflexGameMusic.Status(musicFolder, ReflexSongLibrary.Unleashed);
        }

        static byte[] ReadHead(UnPak pak, UnPak.Entry e)
        {   // (the header only: the songs are 6 - 11 MB each)
            var head = new UnPak.Entry { Name = e.Name, Offset = e.Offset, Size = Math.Min(e.Size, 256u) };
            return pak.Read(head);
        }

        static int DataOffset(byte[] b)
        {
            int at = 12;
            while (at + 8 <= b.Length)
            {
                string id = Encoding.ASCII.GetString(b, at, 4); int size = BitConverter.ToInt32(b, at + 4);
                if (id == "data") return at + 8;
                if (size < 0) break;
                at += 8 + size + (size & 1);
            }
            throw new InvalidDataException("no data chunk");
        }

        static long DeclaredData(byte[] b) => BitConverter.ToUInt32(b, DataOffset(b) - 4);

        static string Clean(string s) => (s ?? "").Trim().Trim('"').Trim();

        /// "AUTHORITY ZERO" -> "Authority Zero", "SATURDAY NIGHT (ROCK MIX)" -> "Saturday Night (Rock Mix)", "LET'S RIDE" -> "Let's Ride";
        /// a name in mixed case is kept as it is.
        public static string TitleCase(string s)
        {
            if (string.IsNullOrEmpty(s) || s.Any(char.IsLower)) return s;
            var sb = new StringBuilder(s.Length);
            bool start = true;
            foreach (char c in s.ToLowerInvariant())
            {
                sb.Append(start ? char.ToUpperInvariant(c) : c);
                start = c == ' ' || c == '(' || c == '-' || c == '/' || c == '"';
            }
            return sb.ToString();
        }

        // ------------------------------------------------------------------------------------------------ the decoder

        static readonly int[] IndexTable = { -1, -1, -1, -1, 2, 4, 6, 8, -1, -1, -1, -1, 2, 4, 6, 8 };
        static readonly int[] StepTable =
        {
            7, 8, 9, 10, 11, 12, 13, 14, 16, 17, 19, 21, 23, 25, 28, 31, 34, 37, 41, 45, 50, 55, 60, 66, 73, 80, 88, 97, 107, 118, 130, 143,
            157, 173, 190, 209, 230, 253, 279, 307, 337, 371, 408, 449, 494, 544, 598, 658, 724, 796, 876, 963, 1060, 1166, 1282, 1411, 1552,
            1707, 1878, 2066, 2272, 2499, 2749, 3024, 3327, 3660, 4026, 4428, 4871, 5358, 5894, 6484, 7132, 7845, 8630, 9493, 10442, 11487,
            12635, 13899, 15289, 16818, 18500, 20350, 22385, 24623, 27086, 29794, 32767,
        };

        struct Ima { public int pred, index; }
        static short Step(ref Ima s, int nib)
        {
            int step = StepTable[s.index], diff = step >> 3;
            if ((nib & 4) != 0) diff += step;
            if ((nib & 2) != 0) diff += step >> 1;
            if ((nib & 1) != 0) diff += step >> 2;
            s.pred += (nib & 8) != 0 ? -diff : diff;
            if (s.pred > 32767) s.pred = 32767; else if (s.pred < -32768) s.pred = -32768;
            s.index += IndexTable[nib]; if (s.index < 0) s.index = 0; else if (s.index > 88) s.index = 88;
            return (short)s.pred;
        }

        /// An Unleashed .wav decoded to interleaved PCM16, its channels kept (stereo: low nibble left, high nibble right).
        public static short[] Decode(byte[] wav, out int rate, out int channels)
        {
            var (r, ch, _) = UnleashedEngineSounds.Header(wav);
            rate = r; channels = ch;
            if (r <= 0) throw new InvalidDataException("not a RIFF/WAVE file");
            if (ch != 1 && ch != 2) throw new InvalidDataException(ch + " channels");
            int at = DataOffset(wav);
            long declared = BitConverter.ToUInt32(wav, at - 4);
            int bytes = (int)Math.Min(declared, wav.Length - at);
            var o = new short[bytes * 2]; Ima a = default, c = default;
            if (ch == 2)
                for (int i = 0; i < bytes; i++) { int v = wav[at + i]; o[2 * i] = Step(ref a, v & 15); o[2 * i + 1] = Step(ref c, v >> 4); }
            else
                for (int i = 0; i < bytes; i++) { int v = wav[at + i]; o[2 * i] = Step(ref a, v & 15); o[2 * i + 1] = Step(ref a, v >> 4); }
            return o;
        }

        /// Interleaved PCM16 as a RIFF/WAVE file.
        public static void WritePcmWave(string path, short[] pcm, int rate, int channels)
        {
            using (var f = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.None, 1 << 16))
            using (var w = new BinaryWriter(f, Encoding.ASCII))
            {
                long data = (long)pcm.Length * 2;
                w.Write(Encoding.ASCII.GetBytes("RIFF")); w.Write((uint)(36 + data)); w.Write(Encoding.ASCII.GetBytes("WAVE"));
                w.Write(Encoding.ASCII.GetBytes("fmt ")); w.Write(16); w.Write((ushort)1); w.Write((ushort)channels); w.Write(rate); w.Write(rate * 2 * channels); w.Write((ushort)(2 * channels)); w.Write((ushort)16);
                w.Write(Encoding.ASCII.GetBytes("data")); w.Write((uint)data);
                var buf = new byte[pcm.Length * 2];
                Buffer.BlockCopy(pcm, 0, buf, 0, buf.Length);   // (little-endian machines: the order RIFF wants)
                if (!BitConverter.IsLittleEndian) for (int i = 0; i < buf.Length; i += 2) { byte t = buf[i]; buf[i] = buf[i + 1]; buf[i + 1] = t; }
                w.Write(buf);
            }
        }

        // ------------------------------------------------------------------------------------------------ a song

        /// One song: decoded, encoded into path (with its tags), the result checked.
        static void Transcode(string ffmpeg, string encoder, UnleashedSong s, byte[] wav, string path, CancellationToken cancel)
        {
            var pcm = Decode(wav, out int rate, out int ch);
            long frames = pcm.Length / ch;
            string tmp = Path.Combine(Path.GetDirectoryName(path), "." + Guid.NewGuid().ToString("N").Substring(0, 8) + ".pcm.wav");
            try
            {
                WritePcmWave(tmp, pcm, rate, ch);
                pcm = null;
                cancel.ThrowIfCancellationRequested();
                bool ogg = encoder == "libvorbis";
                var args = new List<string> { "-nostdin", "-hide_banner", "-v", "error", "-y", "-i", tmp, "-map", "0:a:0", "-map_metadata", "-1", "-c:a", encoder, "-q:a", ogg ? VorbisQuality : Mp3Quality };
                if (!ogg) { args.Add("-id3v2_version"); args.Add("3"); }
                foreach (var (k, v) in new[] { ("title", s.title), ("artist", s.artist), ("album", ReflexSongLibrary.Unleashed.album), ("date", Year) }) { args.Add("-metadata"); args.Add(k + "=" + v); }
                args.Add("-f"); args.Add(ogg ? "ogg" : "mp3"); args.Add(path);
                var (code, _, errors) = AliveMusic.Run(ffmpeg, args, cancel, 300000);
                if (code != 0 || !File.Exists(path)) throw new UxException(s.Label + ": ffmpeg could not convert it (" + (FirstLine(errors).Length > 0 ? FirstLine(errors) : "exit code " + code) + ")");
                if (FirstLine(errors).Length > 0) throw new UxException(s.Label + ": ffmpeg reported an error while converting it (" + FirstLine(errors) + ")");
            }
            finally { try { File.Delete(tmp); } catch (Exception) { } }
            var (c2, _, e2) = AliveMusic.Run(ffmpeg, new List<string> { "-nostdin", "-hide_banner", "-v", "error", "-i", path, "-f", "null", "-" }, cancel, 300000);
            if (c2 != 0 || FirstLine(e2).Length > 0) throw new UxException(s.Label + ": the converted file does not decode cleanly (" + (FirstLine(e2).Length > 0 ? FirstLine(e2) : "exit code " + c2) + ")");
            if (encoder == "libvorbis")
            {
                long got = AliveMusic.OggSamples(path);
                if (Math.Abs(got - frames) > 4096) throw new UxException(s.Label + ": the converted file is " + (got / (double)rate).ToString("0.0", CultureInfo.InvariantCulture) + " s long, the song " + (frames / (double)rate).ToString("0.0", CultureInfo.InvariantCulture) + " s");
            }
        }

        static string FirstLine(string s) { s = (s ?? "").Trim(); int n = s.IndexOf('\n'); return (n < 0 ? s : s.Substring(0, n)).Trim(); }

        // ------------------------------------------------------------------------------------------------ the import

        /// Converts the soundtrack into musicFolder/MX vs ATV Unleashed (ReflexGameMusic.Install's rules). data: the Unleashed data folder;
        /// ffmpeg: the executable (null: not found). Never throws: the result says what happened. progress: (step, 0..1).
        public static ReflexGameMusicResult Import(UnleashedMusicSource src, string data, string musicFolder, string ffmpeg, Func<string, long?> freeBytes, Action<string> log,
                                                   Action<string, float> progress, CancellationToken cancel)
        {
            ReflexGameMusicResult Fail(string why) => new ReflexGameMusicResult { state = ReflexGameMusicState.Failed, error = why };
            if (src == null || src.songs.Count == 0) return Fail("No MX vs ATV Unleashed soundtrack was found (data\\" + UnleashedEngineSounds.PakName + ": " + ListEntry + ").");
            if (!src.Ok) return Fail("The soundtrack can't be imported: " + src.problem);
            if (string.IsNullOrEmpty(ffmpeg)) return Fail(FfmpegMissing);
            progress?.Invoke("Checking ffmpeg", 0f);
            string encoder = AliveMusic.Encoder(ffmpeg);
            if (encoder == null) return Fail("This ffmpeg (" + ffmpeg + ") can't encode Ogg Vorbis (libvorbis) or MP3 (libmp3lame): the Unleashed songs need one of them.");
            UnPak pak;
            try { pak = UnleashedEngineSounds.OpenAud(data); }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException || e is InvalidDataException) { return Fail("Aud.pak can't be read: " + e.Message); }
            using (pak)
            {
                var gate = new object();
                string ext = encoder == "libvorbis" ? ".ogg" : ".mp3";
                var songs = src.songs.Select(s => new ReflexGameSong
                {
                    fileName = ReflexGameMusic.SongFileName(s.artist, s.title, ext), artist = s.artist, title = s.title,
                    extra = new JObj().Set("entry", s.entry).Set("encoder", encoder),
                    write = (path, c) =>
                    {
                        byte[] wav;
                        lock (gate) { var e = pak.Find(s.entry); if (e == null) throw new UxException(s.Label + " (" + s.entry + ") is not in " + UnleashedEngineSounds.PakName); wav = pak.Read(e); }
                        Transcode(ffmpeg, encoder, s, wav, path, c);
                    },
                }).ToList();
                var source = new JObj().Set("game", "MX vs ATV Unleashed (PC)").Set("from", UnleashedEngineSounds.PakName).Set("list", ListEntry).Set("encoder", encoder);
                return ReflexGameMusic.Install(musicFolder, ReflexSongLibrary.Unleashed, ImporterVersion, source, songs, src.MusicBytes, freeBytes, log, progress, cancel);
            }
        }

        public const string FfmpegMissing = "The Unleashed songs are converted with ffmpeg, which was not found: put an ffmpeg build in the ffmpeg folder beside the game (the Windows download has one) or set REFLEX_FFMPEG.";
    }
}
