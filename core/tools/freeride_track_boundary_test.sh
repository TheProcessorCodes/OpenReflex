#!/bin/bash
# freeride_track_boundary_test.sh [windows build dir [deps]] -- FREE RIDE TRACK BOUNDARY (tools/freeride_track_boundary_test.c): the gate fixtures,
# then, when FRB_INSTALL (an install / the client's game files) and FRB_TRACKS (';'-separated built track folders whose level is
# Beta_Fmx_Track_Slot_1: the Untamed freestyle worlds) are set, a headless ride over each (tools/freeride_borders.c, FRB_MOUNT): the
# track's own reset region loads, and riding into it at FRB_CB (default 4) triangles puts the rider back (reason 5, a JUMP back out of
# it, never past the heightfield's edge), with FREE RIDE WITHOUT BORDERS off (0) and on (1).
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
  build freeride_track_boundary_test
  "$W/freeride_track_boundary_test.exe"
  RIDE="$W/freeride_borders.exe"
  [ -z "${FRB_INSTALL:-}" ] || build freeride_borders
else
  O="${RX_TEST_OUT:-$C/build/freeride_track_boundary}"; mkdir -p "$O"
  source "$C/tools/product_link.sh"
  rx_product_objs
  rx_link_driver "$O/freeride_track_boundary_test" "$C/tools/freeride_track_boundary_test.c"
  "$O/freeride_track_boundary_test"
  RIDE="$O/freeride_borders"
  [ -z "${FRB_INSTALL:-}" ] || rx_link_driver "$RIDE" "$C/tools/freeride_borders.c"
fi
[ -n "${FRB_INSTALL:-}" ] && [ -n "${FRB_TRACKS:-}" ] || { echo "(no FRB_INSTALL / FRB_TRACKS: the headless ride is skipped)"; exit 0; }
fail=0
export WSLENV="${WSLENV:+$WSLENV:}FRB_MOUNT:FRB_PROBES:FRB_CB:FRB_TRACE"   # WSL hands these to the Windows .exe
IFS=';' read -r -a tracks <<< "$FRB_TRACKS"
for t in "${tracks[@]}"; do
  name=$(printf '%s' "$t" | tr '\\' '/'); name=${name##*/}
  for mode in 0 1; do
    out=$(FRB_MOUNT="$t" FRB_PROBES="${FRB_PROBES:-reg,ring,gap}" "$RIDE" "$FRB_INSTALL" Beta_Fmx_Track_Slot_1 -1 "$mode" FreeRide 9 "${FRB_FRAMES:-900}" 2>&1 | tr -d '\r') || true
    echo "$out" | grep -E '^(REGION|REG |GAP |REGIONSTAT|END)|TRACK REGION' | sed "s|^|  [$name mode $mode] |" || true
    # reg<k>: rides into Untamed's crowd triangles, each put back (a PUTBACK of reason 5)
    n=$(echo "$out" | grep -c '^PROBE reg[0-9]* end' || true)
    back=$(echo "$out" | grep -E '^  PUTBACK reg[0-9]+ .*reason 5' | awk '{print $2}' | sort -u | wc -l)
    # ring<k> / gap<k>: every one ends inside the perimeter, never more than 2 frames in a row in the reset region, never past the edge
    nr=$(echo "$out" | grep -cE '^REGIONSTAT (ring|gap)[0-9]+ ' || true)
    good=$(echo "$out" | grep -E '^REGIONSTAT (ring|gap)[0-9]+ end_in_region 0 .* max_region_run [012] ' | wc -l)
    past=$(echo "$out" | grep -E '^PROBE (reg|ring|gap)[0-9]* end' | grep -c 'past_edge yes' || true)
    stopped=$(echo "$out" | grep -E '^REGIONSTAT (ring|gap)[0-9]+ .* putbacks [1-9]' | wc -l)
    if ! echo "$out" | grep -q '^REGION [1-9]'; then echo "FAIL $name mode $mode: the track's reset region did not load"; fail=1
    elif [ "$back" -eq 0 ] || [ "$past" -ne 0 ] || [ "$nr" -lt 10 ] || [ "$good" -ne "$nr" ]; then echo "FAIL $name mode $mode: crowd probes put back $back of $n; perimeter probes inside at the end $good of $nr; $past past the edge"; fail=1
    else echo "ok   $name mode $mode: crowd probes put back $back of $n; $good of $nr perimeter probes (8 compass, 2 crowd-band ends) end inside the perimeter ($stopped of them put back at it, the others stopped before it), none past the edge"; fi
  done
done
[ $fail -eq 0 ] && echo "PASS FREE RIDE TRACK BOUNDARY (headless rides)" || { echo "FAIL FREE RIDE TRACK BOUNDARY (headless rides)"; exit 1; }
