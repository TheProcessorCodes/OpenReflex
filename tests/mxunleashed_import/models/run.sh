#!/bin/sh
# tests/mxunleashed_import/models/run.sh <scratch dir> <extracted root> <pc reference root>   (MXU_TOOLS=<study tools folder>)
# The MX Unleashed (PS2) model / texture / material readers (MxuPsg, MxuPst, MxuPsm: built outside Unity by build.sh) on the files of
# an extracted disc (<extracted root>: <id>/geom/*.psg, tex/*.pst|*.psm ...) and against the PC game's files (<pc reference root>):
#   1. scan   every .psg parsed (through UnDxg.Parse) and read the way UnScenery reads a model, every .pst decoded (through UnDxt.Decode;
#             the 0 byte ones refused), every .psm rewritten and read as an INI
#   2. dump   every MXU_STEP-th (default 1: all) .psg and .pst against the Python decoders of the study (MXU_TOOLS, required:
#             a folder with psg.py, pst.py; numpy): counts, bounds, MD5 of positions / normals / uvs / colours / palette slots /
#             triangles, MD5 of the RGBA pixels
#   3. pc     the models both games have: bounds, triangle counts, winding, vertex colours against UnDxg.Parse of the PC .dxg
#   4. psm    the materials both games have: the pass states UnScenery reads, MxuPsm.ToDxm against the PC .dxm
#   PYTHON    default "python -I"
# Nothing outside <scratch> is written. Exit 0: MXU MODEL TESTS PASS.
set -eu
HERE=$(cd "$(dirname "$0")" && pwd)
S=${1:?scratch dir}; X=${2:?extracted root}; REF=${3:?pc reference root}
TOOLS=${MXU_TOOLS:?MXU_TOOLS must name the folder with psg.py and pst.py}; STEP=${MXU_STEP:-1}; PY=${PYTHON:-python -I}
mkdir -p "$S"
sh "$HERE/build.sh" "$S" > /dev/null
case "$(uname -s)" in
MINGW*|MSYS*|CYGWIN*) DN=${RX_DOTNET:-"C:/Program Files/dotnet/dotnet.exe"} ;;
*) DN=/Applications/Unity/Hub/Editor/6000.6.1f1/Unity.app/Contents/Resources/Scripting/DotNetSdk/dotnet ;;
esac
export DOTNET_CLI_TELEMETRY_OPTOUT=1
FAILS=0
"$DN" "$S/bin/MxuModels.dll" scan "$X" || FAILS=$((FAILS + 1))
"$DN" "$S/bin/MxuModels.dll" dump "$X" "$STEP" | tr -d '\r' > "$S/dump-cs.txt"
# shellcheck disable=SC2086
$PY "$HERE/pydump.py" "$TOOLS" "$X" "$STEP" | tr -d '\r' > "$S/dump-py.txt"
N=$(grep -c '^psg ' "$S/dump-cs.txt" || true); T=$(grep -c '^pst ' "$S/dump-cs.txt" || true)
if [ "$N" -gt 0 ] && cmp -s "$S/dump-cs.txt" "$S/dump-py.txt"; then echo "dump  $N models and $T textures: the same as the Python decoders"; echo "DUMP PASS"
else echo "DUMP FAIL: $(diff "$S/dump-py.txt" "$S/dump-cs.txt" | grep -c '^>' || true) of $N + $T lines differ ($S/dump-py.txt, $S/dump-cs.txt)"; FAILS=$((FAILS + 1)); fi
"$DN" "$S/bin/MxuModels.dll" pc "$X" "$REF" || FAILS=$((FAILS + 1))
"$DN" "$S/bin/MxuModels.dll" psm "$X" "$REF" > "$S/psm.txt" || FAILS=$((FAILS + 1))
grep -v '^DIFF ' "$S/psm.txt"; echo "      ($(grep -c '^DIFF ' "$S/psm.txt" || true) DIFF lines in $S/psm.txt)"
if [ "$FAILS" -eq 0 ]; then echo "MXU MODEL TESTS PASS"; else echo "MXU MODEL TESTS FAIL ($FAILS)"; exit 1; fi
