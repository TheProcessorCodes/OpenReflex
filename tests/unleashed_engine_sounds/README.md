# tests/unleashed_engine_sounds

The MX vs ATV Unleashed engine sound importer (`Content/UnleashedImport/UnleashedEngineSounds.cs`) and its state machine
(`Content/UnleashedEngineSets.cs`, `UnleashedEngineMachine`) outside Unity, against .NET 8.

    tests/unleashed_engine_sounds/run.sh <scratch> --data "<Unleashed>/data" [--ride]

Imports the four engine sets from `Aud.pak` into `<scratch>/content/UnleashedEngineSounds/` (never into the game files), reads them back,
and with `--ride` renders a scripted ride per set to `<scratch>/content/ride_<SET>.wav` (the recordings mixed at their own rate, as the game
plays them), printing every state change; it fails when a state is never reached. The decoder was checked sample for sample against
CPython's `audioop.adpcm2lin` (IMA, nibbles swapped) on all 86 recordings (2026-12-18).
