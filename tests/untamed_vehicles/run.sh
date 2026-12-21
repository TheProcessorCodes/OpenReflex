#!/bin/sh
# tests/untamed_vehicles/run.sh <scratch dir> [--out DIR] [--vehicles all|slug,slug] [--determinism] [--install] [--no-physics]
# Builds the test (build.sh) and runs it headless: MX vs ATV Untamed's trophy trucks and buggies converted from the player's disc into
# .rxmod vehicle folders (core/plan/UNTAMED_VEHICLES.md), each folder checked (see Program.cs) and a table printed.
#   --out DIR       where the folders go: DIR/UntamedVehicles/<slug> (default <scratch>/out)
#   --vehicles      which machines (default all 16); slugs as the table prints them (tt-fierce, db-vulture ...)
#   --determinism   converts every chosen machine twice and compares the bytes (default: the first one only)
#   --install       also runs the installer (Import + ImportState) for the first machine into <scratch>/content
#   --no-physics    converts without UntamedVehiclePhysics.Build (its fallback: no physics file, the importer's own stand)
# Inputs (environment; without them the result is INCOMPLETE):
#   UX_DISC_ISO     the MX vs ATV Untamed disc image          UX_DISC_FOLDER  the extracted disc (the folder holding Database and AI)
#   UX_REFLEX       an original MX vs ATV Reflex install      UX_CLIENT_LIB   the Open Reflex client's "game files" folder
# Everything is written below <scratch> and DIR. Exit 0: every check ran and passed.
set -eu
HERE=$(cd "$(dirname "$0")" && pwd); S=${1:?scratch dir}; shift
sh "$HERE/build.sh" "$S" > /dev/null
case "$(uname -s)" in
MINGW*|MSYS*|CYGWIN*) DN=${RX_DOTNET:-"C:/Program Files/dotnet/dotnet.exe"} ;;
*) DN=/Applications/Unity/Hub/Editor/6000.6.1f1/Unity.app/Contents/Resources/Scripting/DotNetSdk/dotnet ;;
esac
DOTNET_CLI_TELEMETRY_OPTOUT=1 "$DN" "$S/bin/untamed_vehicles.dll" "$@" --scratch "$S"
