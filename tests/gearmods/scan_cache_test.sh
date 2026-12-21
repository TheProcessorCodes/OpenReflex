#!/bin/sh
# scan_cache_test.sh <scratch dir> <packed Database dir> [copies] -- KitPacks.ScanCache outside Unity (a rescan reads again only the changed
# packs): builds the pack readers (as table_test.sh does) + ScanCacheTest.cs with Unity 6000.6.1f1's bundled csc against .NET 8 and runs it.
# The Database dir must be a packed original install (its .dx9.package files: the Steam folder's Database); it is only read, the test packs go
# to <scratch>/Gear. UNITY_DATA: the editor's data folder (default: the macOS editor's Scripting folder). Exit 0: SCAN CACHE PASS.
set -eu
HERE=$(cd "$(dirname "$0")" && pwd); ROOT=$(cd "$HERE/../.." && pwd); S=${1:?scratch dir}; DB=${2:?packed Database dir}; shift 2
U=${UNITY_DATA:-/Applications/Unity/Hub/Editor/6000.6.1f1/Unity.app/Contents/Resources/Scripting}; D=$U/DotNetSdk
DOTNET="$D/dotnet"; [ -x "$DOTNET" ] || DOTNET="$D/dotnet.exe"
CSC=$(ls "$D"/sdk/*/Roslyn/bincore/csc.dll | head -1)
REF=$(ls -d "$D"/packs/Microsoft.NETCore.App.Ref/8.*/ref/net8.0 | head -1)
FW=$(ls "$D"/shared/Microsoft.NETCore.App | head -1)
C="$ROOT/Unity/Reflex/Assets/Scripts/Content"
mkdir -p "$S/bin"
"$DOTNET" "$CSC" -nologo -noconfig -nostdlib+ -target:exe -langversion:9 -nowarn:1701,1702,0618 $(for f in "$REF"/*.dll; do printf -- '-r:%s ' "$f"; done) \
  -r:"$U/Managed/UnityEngine/UnityEngine.CoreModule.dll" -r:"$U/Managed/UnityEngine/UnityEngine.ScriptingModule.dll" -out:"$S/bin/ScanCacheTest.dll" \
  "$C/KitPacks.cs" "$C/RfxData.cs" "$C/Bxml.cs" "$C/LzxDecoder.cs" "$C/ReflexGameTables.cs" "$C/TrackArchives.cs" "$C/ReflexMods.cs" "$C/ReflexPaths.cs" \
  "$HERE/Stubs.cs" "$HERE/ScanCacheTest.cs"
cp "$U/Managed/UnityEngine/UnityEngine.CoreModule.dll" "$S/bin/"
printf '{"runtimeOptions":{"tfm":"net8.0","framework":{"name":"Microsoft.NETCore.App","version":"%s"}}}\n' "$FW" > "$S/bin/ScanCacheTest.runtimeconfig.json"
DOTNET_CLI_TELEMETRY_OPTOUT=1 "$DOTNET" "$S/bin/ScanCacheTest.dll" "$S" "$DB" "$@"
