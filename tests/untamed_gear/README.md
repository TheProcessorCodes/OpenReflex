# untamed_gear

Headless check of the MX vs ATV Untamed rider gear converter
(`Unity/Reflex/Assets/Scripts/Content/UntamedImport/UntamedGear*.cs`), without Unity.
It reads the Xbox 360 disc and writes OpenReflex gear mod folders (`untamed-<slot>-<model>`,
`rig: "untamed"`) into an output folder, never into Mods.

    tests/untamed_gear/run.sh <scratch> --disc <disc folder or iso> [options]

`<scratch>` holds the build (`bin/UntamedGear.dll`) and, by default, the output (`converted/`).
The disc may also come from `UX_DISC_FOLDER` or `UX_DISC_ISO`.

Options:

- `--list` lists every gear piece (slot, model, colourway, packages) and the models no piece uses.
- `--gear all|<slot>|<slug>` converts all gear, one slot (`helmet`, `goggles`, `jersey`, `boots`,
  `chest_protector`) or one model by slug (for example `untamed-helmet-helmet-agv`).
- `--limit N` converts only the first N models.
- `--out <dir>` writes the mod folders there (default `<scratch>/converted`).
- `--enhance cpu|classic|nearest2` sends every colour map through a texture enhancer (UntamedGear.Materials.cs "the
  enhancement"): `cpu` the game's network on the CPU (Real-ESRGAN 4x, then down to the slot's cap; the weights the game ships,
  run.sh sets `UNL_GEAR_WEIGHTS`), `classic` the fallback, `nearest2` a 2x test one. With `cpu` about 16 minutes on 16 threads.
- `--install <dir>` also installs the models into `<dir>/UntamedGear` and checks their state against the enhancers' Ids and
  a version-2 import (the outdated rule).
- `--ref <dir>` (with `--check`): an earlier output without an enhancer; every colour map must be its size times the net factor
  of its slot's cap, every normal and SFX map its size.
- `--check` reads every written folder back: mod.json, the rxmesh (rig node names, weights,
  normals, bounds per slot), every PNG, the name / number (a suit's `plate` material with uv1,
  a chest protector's `number_plate`, `invertText` on suits and protectors only), `enhanced` (the enhancer's Id), alpha only
  on a cut-out's colour map, and with
  `--gear all` the expected counts (283 pieces in 56 models).

Example (full run, about 7 s after the build):

    tests/untamed_gear/run.sh "$TMP/uxgear" --disc "<disc folder or .iso>" --gear all --check

`build.sh` compiles the foundation sources, the Untamed check sources and `sources.txt` with csc
(Windows: VS Build Tools csc + .NET 8; macOS: the dotnet SDK's csc).
