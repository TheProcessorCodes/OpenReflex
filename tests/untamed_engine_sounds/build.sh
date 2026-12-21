#!/bin/sh
# tests/untamed_engine_sounds/build.sh <scratch dir> -- builds the MX vs ATV Untamed engine sound importer (UntamedEngineSounds.cs, UntamedEngineSets.cs)
# outside Unity, against .NET 8: the converter's foundation (tests/untamed_convert/foundation.txt) and the converter itself
# (tests/untamed_convert/check/sources.txt: the foundation's readers name parts of it) + sources.txt + the shared test helper
# (tests/untamed_convert/UxTest.cs) + Program.cs into <scratch>/bin/UntamedEngine.dll with its runtimeconfig, as tests/untamed_convert/build.sh
# does (the same compilers: Git Bash on Windows with a Roslyn csc.exe, RX_CSC / RX_DOTNET_SHARED override; macOS: Unity's bundled csc).
# Paths with spaces work (a response file). Prints the dll's path.
set -eu
HERE=$(cd "$(dirname "$0")" && pwd); ROOT=$(cd "$HERE/../.." && pwd); S=${1:?scratch dir}; C="$ROOT/tests/untamed_convert"
FLAGS="-nologo -nostdlib+ -target:exe -langversion:9 -optimize+ -nowarn:1701,1702,0618,0649,0169,0414"
mkdir -p "$S/bin"
LIST="$S/UntamedEngine.sources"
: > "$LIST"
for l in "$C/foundation.txt" "$C/check/sources.txt" "$HERE/sources.txt"; do
  tr -d '\r' < "$l" | while IFS= read -r line; do
    case "$line" in ''|'#'*|tests/*) continue ;; esac
    [ -f "$ROOT/$line" ] || { echo "$l: no such file: $line" >&2; exit 2; }
    printf '%s\n' "$ROOT/$line" >> "$LIST"
  done
done
printf '%s\n' "$C/UxTest.cs" "$HERE/Program.cs" >> "$LIST"
sort -u "$LIST" -o "$LIST"
case "$(uname -s)" in
MINGW*|MSYS*|CYGWIN*)
  CSC=${RX_CSC:-"C:/Program Files (x86)/Microsoft Visual Studio/2022/BuildTools/MSBuild/Current/Bin/Roslyn/csc.exe"}
  R=${RX_DOTNET_SHARED:-$(ls -d "C:/Program Files/dotnet/shared/Microsoft.NETCore.App"/8.* | tail -1)}
  FW=$(basename "$R")
  { echo "$FLAGS"
    for f in "$R"/*.dll; do
      case "$(basename "$f")" in *Native*) ;; System.*|Microsoft.CSharp.dll|Microsoft.VisualBasic*.dll|Microsoft.Win32.*|mscorlib.dll|netstandard.dll|WindowsBase.dll) echo "-r:\"$(cygpath -w "$f")\"";; esac
    done
    echo "-out:\"$(cygpath -w "$S/bin/UntamedEngine.dll")\""
    while IFS= read -r f; do echo "\"$(cygpath -w "$f")\""; done < "$LIST"
  } > "$S/UntamedEngine.rsp"
  "$CSC" -noconfig "@$(cygpath -w "$S/UntamedEngine.rsp")"
  ;;
*)
  U=/Applications/Unity/Hub/Editor/6000.6.1f1/Unity.app/Contents/Resources/Scripting; D=$U/DotNetSdk
  CSC=$(ls "$D"/sdk/*/Roslyn/bincore/csc.dll | head -1)
  REF=$(ls -d "$D"/packs/Microsoft.NETCore.App.Ref/8.*/ref/net8.0 | head -1)
  FW=$(ls "$D"/shared/Microsoft.NETCore.App | head -1)
  { echo "$FLAGS"
    for f in "$REF"/*.dll; do echo "-r:\"$f\""; done
    echo "-out:\"$S/bin/UntamedEngine.dll\""
    while IFS= read -r f; do echo "\"$f\""; done < "$LIST"
  } > "$S/UntamedEngine.rsp"
  "$D/dotnet" "$CSC" -noconfig "@$S/UntamedEngine.rsp"
  ;;
esac
printf '{"runtimeOptions":{"tfm":"net8.0","framework":{"name":"Microsoft.NETCore.App","version":"%s"},"configProperties":{"System.GC.Server":false,"System.GC.Concurrent":false}}}\n' "$FW" > "$S/bin/UntamedEngine.runtimeconfig.json"
echo "$S/bin/UntamedEngine.dll"
