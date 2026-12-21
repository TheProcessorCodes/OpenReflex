#!/bin/bash
# freeride_course_drag_test.sh [windows build dir] -- FREE RIDE COURSE DRAG fixtures (tools/freeride_course_drag_test.c).
#   no argument: the Mac product objects (core/build.sh via product_link.sh), built and run here.
#   <dir>:       the objects of a core/tools/build_windows.sh build in <dir> (MinGW cross GCC); builds <dir>/freeride_course_drag_test.exe,
#                which runs on Windows (WSL runs it directly: Windows interop).
set -euo pipefail
C="$(cd "$(dirname "$0")/.." && pwd)"
if [ $# -ge 1 ]; then
  W="$(cd "$1" && pwd)"; DEPS="${2:-$C/../builds/windows/plugin/deps}"
  objs=(); for o in "$W"/obj/*.o; do objs+=("$o"); done
  x86_64-w64-mingw32-gcc -std=c11 -O2 -Wall -Wextra -Wno-comment -fno-fast-math -ffp-contract=off -fwrapv -fno-strict-aliasing -D_WIN32_WINNT=0x0602 \
    -I"$C/include" -I"$C/src" -I"$C/game" -I"$C/api" -c "$C/tools/freeride_course_drag_test.c" -o "$W/freeride_course_drag_test.o"
  x86_64-w64-mingw32-g++ -o "$W/freeride_course_drag_test.exe" "$W/freeride_course_drag_test.o" "${objs[@]}" "$DEPS/lib/libz.a" -static -static-libgcc -static-libstdc++
  "$W/freeride_course_drag_test.exe"
else
  O="${RX_TEST_OUT:-$C/build/freeride_course_drag}"; mkdir -p "$O"
  source "$C/tools/product_link.sh"
  rx_product_objs
  rx_link_driver "$O/freeride_course_drag_test" "$C/tools/freeride_course_drag_test.c"
  "$O/freeride_course_drag_test"
fi
