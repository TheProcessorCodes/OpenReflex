#!/bin/bash
# mesh_ground_test.sh [windows build dir [deps]] -- MESH GROUND (tools/mesh_ground_test.c): the marker fixtures, then, when FRB_INSTALL (an
# install / the client's game files) and FRB_TRACKS (';'-separated built all-mesh track folders whose level is Beta_Fmx_Track_Slot_1: the
# Untamed free ride worlds built with their whole ground as mesh) are set, a headless ride over each (tools/freeride_borders.c, FRB_MOUNT):
# the track loads, its marker is read ("rxcore: MESH GROUND"), and the riders of the off<k> probes ride away from the spawn on the mesh
# ground without a reset.
#   no argument: the Mac product objects (core/build.sh via product_link.sh), built and run here.
#   <dir>:       the objects of a core/tools/build_windows.sh build in <dir> (MinGW cross GCC); builds the .exe files in <dir>, which run on
#                Windows (WSL runs them directly: Windows interop; FRB_INSTALL / FRB_TRACKS then take Windows paths).
set -euo pipefail
C="$(cd "$(dirname "$0")/.." && pwd)"
if [ $# -ge 1 ]; then
  W="$(cd "$1" && pwd)"; DEPS="${2:-$C/../builds/windows/plugin/deps}"
  objs=(); for o in "$W"/obj/*.o; do objs+=("$o"); done
  build() {   # build <name>: tools/<name>.c -> $W/<name>.exe
    x86_64-w64-mingw32-gcc -std=c11 -O2 -Wall -Wextra -Wno-comment -fno-fast-math -ffp-contract=off -fwrapv -fno-strict-aliasing -D_WIN32_WINNT=0x0602 \
      -I"$C/include" -I"$C/src" -I"$C/game" -I"$C/api" -c "$C/tools/$1.c" -o "$W/$1.o"
    x86_64-w64-mingw32-g++ -o "$W/$1.exe" "$W/$1.o" "${objs[@]}" "$DEPS/lib/libz.a" -static -static-libgcc -static-libstdc++
  }
  build mesh_ground_test
  "$W/mesh_ground_test.exe"
  RIDE="$W/freeride_borders.exe"
  [ -z "${FRB_INSTALL:-}" ] || build freeride_borders
else
  O="${RX_TEST_OUT:-$C/build/mesh_ground}"; mkdir -p "$O"
  source "$C/tools/product_link.sh"
  rx_product_objs
  rx_link_driver "$O/mesh_ground_test" "$C/tools/mesh_ground_test.c"
  "$O/mesh_ground_test"
  RIDE="$O/freeride_borders"
  [ -z "${FRB_INSTALL:-}" ] || rx_link_driver "$RIDE" "$C/tools/freeride_borders.c"
fi
[ -n "${FRB_INSTALL:-}" ] && [ -n "${FRB_TRACKS:-}" ] || { echo "(no FRB_INSTALL / FRB_TRACKS: the headless ride is skipped)"; exit 0; }
fail=0
export WSLENV="${WSLENV:+$WSLENV:}FRB_MOUNT:FRB_PROBES:FRB_CB:FRB_TRACE"   # WSL hands these to the Windows .exe
IFS=';' read -r -a tracks <<< "$FRB_TRACKS"
for t in "${tracks[@]}"; do
  name=$(printf '%s' "$t" | tr '\\' '/'); name=${name##*/}
  out=$(FRB_MOUNT="$t" FRB_PROBES="${FRB_PROBES:-off}" "$RIDE" "$FRB_INSTALL" Beta_Fmx_Track_Slot_1 -1 0 FreeRide 9 "${FRB_FRAMES:-600}" 2>&1 | tr -d '\r') || true
  echo "$out" | grep -E '^(PROBE|END)|MESH GROUND|TRACK REGION' | sed "s|^|  [$name] |" || true
  n=$(echo "$out" | grep -c '^PROBE off[0-9]* end' || true)
  if ! echo "$out" | grep -q 'MESH GROUND'; then echo "FAIL $name: the track's mesh-ground marker was not read"; fail=1
  elif [ "$n" -lt 4 ]; then echo "FAIL $name: $n of 4 off-course probes ended"; fail=1
  else echo "ok   $name: the marker was read; $n off-course probes rode the mesh ground"; fi
done
[ $fail -eq 0 ] && echo "PASS MESH GROUND (headless rides)" || { echo "FAIL MESH GROUND (headless rides)"; exit 1; }
