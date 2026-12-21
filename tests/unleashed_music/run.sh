#!/bin/sh
# tests/unleashed_music/run.sh <scratch dir> [--data DIR] [--ffmpeg EXE] [--out DIR] [--decode-only] -- builds (build.sh) and runs the MX vs ATV Unleashed
# soundtrack import outside Unity (Program.cs: the options and checks). The game: --data (its data folder, holding Aud.pak), else
# UNL_DATA; ffmpeg: --ffmpeg, else REFLEX_FFMPEG. Writes only below <scratch> (--out: default <scratch>/Music); never into the game files.
set -eu
HERE=$(cd "$(dirname "$0")" && pwd); S=${1:?scratch dir}; shift
"$HERE/build.sh" "$S" > /dev/null
case "$(uname -s)" in
MINGW*|MSYS*|CYGWIN*) DN=${RX_DOTNET:-"C:/Program Files/dotnet/dotnet.exe"} ;;
*) DN=/Applications/Unity/Hub/Editor/6000.6.1f1/Unity.app/Contents/Resources/Scripting/DotNetSdk/dotnet ;;
esac
DOTNET_CLI_TELEMETRY_OPTOUT=1 "$DN" "$S/bin/unlmusic.dll" --scratch "$S" "$@"
