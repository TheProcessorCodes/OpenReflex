#!/bin/sh
# tests/untamed_vehicles/build.sh <scratch dir> -- builds the Untamed machine importer's test outside Unity, against .NET 8, the way
# tests/untamed_convert/build.sh builds a converter part (see there for the compilers):
#   the converter's foundation (../untamed_convert/foundation.txt) and its stages (../untamed_convert/check/sources.txt: the foundation
#   names them, so it does not compile without; that list's test files are left out) + sources.txt (the importer and what it adds)
#   + ../untamed_convert/UxTest.cs + Program.cs
# into <scratch>/bin/untamed_vehicles.dll with its runtimeconfig. The language version is 9 and unsafe code is off: what compiles here
# compiles in Unity 6. Prints the dll's path.
set -eu
HERE=$(cd "$(dirname "$0")" && pwd); ROOT=$(cd "$HERE/../.." && pwd); C="$HERE/../untamed_convert"; S=${1:?scratch dir}
NAME=untamed_vehicles
FLAGS="-nologo -nostdlib+ -target:exe -langversion:9 -optimize+ -nowarn:1701,1702,0618,0649,0169,0414"
mkdir -p "$S/bin"
LIST="$S/$NAME.sources"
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
  # a response file: the paths hold spaces ("Program Files", a checkout folder)
  { echo "$FLAGS"
    for f in "$R"/*.dll; do
      case "$(basename "$f")" in *Native*) ;; System.*|Microsoft.CSharp.dll|Microsoft.VisualBasic*.dll|Microsoft.Win32.*|mscorlib.dll|netstandard.dll|WindowsBase.dll) echo "-r:\"$(cygpath -w "$f")\"";; esac
    done
    echo "-out:\"$(cygpath -w "$S/bin/$NAME.dll")\""
    while IFS= read -r f; do echo "\"$(cygpath -w "$f")\""; done < "$LIST"
  } > "$S/$NAME.rsp"
  "$CSC" -noconfig "@$(cygpath -w "$S/$NAME.rsp")"
  ;;
*)
  U=/Applications/Unity/Hub/Editor/6000.6.1f1/Unity.app/Contents/Resources/Scripting; D=$U/DotNetSdk
  CSC=$(ls "$D"/sdk/*/Roslyn/bincore/csc.dll | head -1)
  REF=$(ls -d "$D"/packs/Microsoft.NETCore.App.Ref/8.*/ref/net8.0 | head -1)
  FW=$(ls "$D"/shared/Microsoft.NETCore.App | head -1)
  { echo "$FLAGS"
    for f in "$REF"/*.dll; do echo "-r:\"$f\""; done
    echo "-out:\"$S/bin/$NAME.dll\""
    while IFS= read -r f; do echo "\"$f\""; done < "$LIST"
  } > "$S/$NAME.rsp"
  "$D/dotnet" "$CSC" -noconfig "@$S/$NAME.rsp"
  ;;
esac
printf '{"runtimeOptions":{"tfm":"net8.0","framework":{"name":"Microsoft.NETCore.App","version":"%s"},"configProperties":{"System.GC.Server":false,"System.GC.Concurrent":false}}}\n' "$FW" > "$S/bin/$NAME.runtimeconfig.json"
echo "$S/bin/$NAME.dll"
