#!/bin/sh
# tests/unleashed_gear/run.sh <scratch dir> [--data DIR] [--list] [--gear all|<slot>|<slug>] [--limit N] [--enhance nearest2|cpu|classic] [--out DIR] [--check] --
# builds (build.sh) and runs the MX vs ATV Unleashed rider gear converter outside Unity (Program.cs: the options). The game: --data (its
# data folder, holding common.pak), else UNL_DATA. Writes only into --out (default <scratch>/converted); never into the game or Mods.
set -eu
HERE=$(cd "$(dirname "$0")" && pwd); S=${1:?scratch dir}; shift
"$HERE/build.sh" "$S" > /dev/null
case "$(uname -s)" in
MINGW*|MSYS*|CYGWIN*) DN=${RX_DOTNET:-"C:/Program Files/dotnet/dotnet.exe"} ;;
*) DN=/Applications/Unity/Hub/Editor/6000.6.1f1/Unity.app/Contents/Resources/Scripting/DotNetSdk/dotnet ;;
esac
# (--enhance cpu: the texture enhancer's weights, the copy the game ships)
UNL_GEAR_WEIGHTS=${UNL_GEAR_WEIGHTS:-"$HERE/../../Unity/Reflex/Assets/ThirdParty/RealESRGAN/Resources/UnGearEnhance/realesr-general-dn50-x4.bytes"}
export UNL_GEAR_WEIGHTS
DOTNET_CLI_TELEMETRY_OPTOUT=1 "$DN" "$S/bin/UnleashedGear.dll" --scratch "$S" "$@"
