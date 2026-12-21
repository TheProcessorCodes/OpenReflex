# unleashed_gear

Headless check of the MX vs ATV Unleashed rider gear converter
(`Unity/Reflex/Assets/Scripts/Content/UnleashedImport/UnleashedGear*.cs`), without Unity.
It reads the PC game's `common.pak` and writes OpenReflex gear mod folders (`unleashed-<slot>-<brand>`,
`rig: "unleashed"`) into an output folder, never into the game or Mods.

    tests/unleashed_gear/run.sh <scratch> --data "<the game's data folder>" [options]

`<scratch>` holds the build (`bin/UnleashedGear.dll`) and, by default, the output (`converted/`).
The data folder (holding `common.pak`; the install folder works too) may also come from `UNL_DATA`.

Options:

- `--list` lists every model (slug, slot, pieces) and piece (texture, colourway name, whether the store sells it).
- `--gear all|<slot>|<slug>` converts all gear, one slot (`helmet`, `goggles`, `jersey`, `boots`) or one model by slug
  (for example `unleashed-jersey-fox`).
- `--limit N` converts only the first N models.
- `--enhance nearest2|cpu|classic` sends every texture through an enhancer: `nearest2` a test one (2x nearest neighbour, `Id`
  `nearest2/1`: the enhancer contract and the `enhanced` field, not quality), `cpu` the game's network on the CPU
  (`UnGearEnhancerCpu`, `realesr-general-dn50-x4/1`; its weights from `--weights <file>` or `UNL_GEAR_WEIGHTS`, which `run.sh`
  points at the copy in `ThirdParty/RealESRGAN`), `classic` the fallback (`UnGearEnhancerClassic`). `--check` then expects every
  map at 2x / 4x its slot's size and `enhanced` = the enhancer's `Id`; `--install` checks the model states against the classic and
  the network Id (a classic import is out of date where the network can run). The log gives the enhancer's time and the estimated
  size (`UnleashedGear.EstimatedBytes`) beside the written one. Without it the textures keep the disc's size.
- `--out <dir>` writes the mod folders there (default `<scratch>/converted`).
- `--install <dir>` also installs the selection the game's way (`UnleashedGear.ImportGear`) into `<dir>/UnleashedGear`
  (a scratch content folder) and checks the model states and `import.json`.
- `--check` reads every written folder back: mod.json (fields, rig, importVersion, enhanced, roles, files), the rxmesh
  (the 21 rig node names, parents, rotations, Reflex's foot frame, weights, normals, winding, bounds per slot, soles at 0,
  no glove or neck vertices on the suit), the name / number (`plate` on suits only, the suit's uv1 square on the back only,
  `invertText` false on suits only), every PNG at its slot's size and opaque, and with `--gear all` the expected counts
  (279 pieces in 60 models).

Example (full run, about 13 s with the build; with `--enhance cpu` about 8 minutes on 16 threads, `--enhance classic` about a minute):

    tests/unleashed_gear/run.sh <out-dir> --data "C:/Program Files (x86)/Steam/steamapps/common/MX vs. ATV Unleashed/data" --gear all --check

`build.sh` compiles `sources.txt` (the converter and the few readers it uses) and `Program.cs` (with its own check helper) with
csc (Windows: VS Build Tools csc + .NET 8; macOS: the dotnet SDK's csc).
