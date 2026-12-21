#!/bin/sh
# tests/untamed_import/import/run.sh <scratch dir> [quick|music|nat|all|both|hide] [--threads N] [--hide A,B --levels a,b]
# Builds (build.sh) and runs the MX vs ATV Untamed import test (Program.cs) outside Unity: the importer converts tracks of the player's
# disc into a scratch Mods/Tracks and the test checks what it wrote, what it left and what it refused. See Program.cs for each check.
#   quick  (default) Norton and Lincoln, the soundtrack part (music), then the nationals part (nat): Crawley Creek A and B together,
#          Pine Lakes, Del Sol: about six minutes
#   all    every track (72; --levels a,b: only those) once, each in an import of its own (its library reads checked per track): about ten minutes, 2.5 GB
# Inputs (environment; a missing one makes the result INCOMPLETE):
#   UX_DISC_ISO     the MX vs ATV Untamed disc image
#   UX_REFLEX       an original MX vs ATV Reflex install, or UX_CLIENT_LIB the Open Reflex client's "game files" folder
#   UX_DISC_FOLDER  (optional) the extracted disc: the differing-disc checks copy Lincoln's and Crawley Creek's files from it into the scratch folder
# Everything is written below <scratch>; the disc and the library are only read. Exit 0: every check ran and passed.
set -eu
HERE=$(cd "$(dirname "$0")" && pwd); ROOT=$(cd "$HERE/../../.." && pwd); S=${1:?scratch dir}; shift
sh "$HERE/build.sh" "$S" > /dev/null
case "$(uname -s)" in
MINGW*|MSYS*|CYGWIN*) DN=${RX_DOTNET:-"C:/Program Files/dotnet/dotnet.exe"} ;;
*) DN=/Applications/Unity/Hub/Editor/6000.6.1f1/Unity.app/Contents/Resources/Scripting/DotNetSdk/dotnet ;;
esac
export UX_BUILD_EXPECTED=${UX_BUILD_EXPECTED:-$ROOT/tests/untamed_convert/check/expected.txt}
DOTNET_CLI_TELEMETRY_OPTOUT=1 "$DN" "$S/bin/import.dll" "$@" --scratch "$S"
