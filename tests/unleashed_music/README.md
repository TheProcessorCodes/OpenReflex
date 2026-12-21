# tests/unleashed_music

The MX vs ATV Unleashed soundtrack import (`Content/UnleashedImport/UnleashedMusic.cs`) outside Unity, against .NET 8.

```sh
tests/unleashed_music/run.sh <scratch> --data "C:/Program Files (x86)/Steam/steamapps/common/MX vs. ATV Unleashed/data" \
    --ffmpeg "<an ffmpeg with libvorbis, e.g. the client's ffmpeg/ffmpeg.exe>" --out <new empty scratch folder>
```

- Reads `data/Aud.pak` only; writes below `<scratch>` and into `--out` (a stand-in for `Mods/Music`: never the real one, which is
  the production library's junction in the worktrees).
- Checks `music.pb`'s list (the retail PC game's 20 songs, title case), decodes every song (stereo 4-bit IMA ADPCM, both channels
  kept) and checks its length, level, clipping, DC and smoothness (lag-1 autocorrelation about 0.95 for music; noise or a wrong
  nibble order / channel split is far lower), writes a 20 s excerpt (`<scratch>/excerpt.wav`), checks SOUNDTRACK's pool, then imports
  into `--out` (Ogg Vorbis, the songs' lengths, tags), checks the music scan marks them MX vs ATV UNLEASHED and that a second import
  keeps them all.
- `--decode-only` skips the import; without ffmpeg the result is INCOMPLETE.

The decoder is sample-identical to CPython's `audioop.adpcm2lin` (each channel's nibbles as one stream, nibble pairs swapped).
2026-12-18: PASS, 20 songs, 65 min, 87 MB of Ogg in 72 s with the 1.7.0 client's ffmpeg.
