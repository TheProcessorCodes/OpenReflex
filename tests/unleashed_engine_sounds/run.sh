#!/bin/sh
# tests/unleashed_engine_sounds/run.sh <scratch dir> [--data DIR] [--out DIR] [--ride] -- builds (build.sh) and runs the MX vs ATV Unleashed
# engine sound importer + state machine outside Unity (Program.cs: the options). The game: --data (its data folder, holding Aud.pak), else
# UNL_DATA. Writes only into --out (default <scratch>/content); never into the game files.
set -eu
HERE=$(cd "$(dirname "$0")" && pwd); S=${1:?scratch dir}; shift
"$HERE/build.sh" "$S" > /dev/null
case "$(uname -s)" in
MINGW*|MSYS*|CYGWIN*) DN=${RX_DOTNET:-"C:/Program Files/dotnet/dotnet.exe"} ;;
*) DN=/Applications/Unity/Hub/Editor/6000.6.1f1/Unity.app/Contents/Resources/Scripting/DotNetSdk/dotnet ;;
esac
DOTNET_CLI_TELEMETRY_OPTOUT=1 "$DN" "$S/bin/UnleashedEngine.dll" --scratch "$S" "$@"
