#!/bin/bash
# build_waypoint_practice_test.sh (waypoint-practice): links core/tools/waypoint_practice_test.c with the objects of a Windows core build
# (core/tools/build_windows.sh <out> <deps>, gcc). Run in WSL:
#   core/tools/build_waypoint_practice_test.sh <core build out dir> <deps dir> <exe>
# then on Windows, beside the install:  WPP_MOUNT=<waypoint track folder> <exe> "<install root>" <level stem> 1
# (practice 1: no countdown, in-place restarts; 0: the control, the countdown runs).
set -eu
C=$(cd "$(dirname "$0")/.." && pwd); O=${1:?core build out dir}; D=${2:?deps dir}; X=${3:?exe}
x86_64-w64-mingw32-gcc -std=c11 -O2 -Wall -Wextra -Wno-comment -fno-fast-math -ffp-contract=off -fwrapv -fno-strict-aliasing -D_WIN32_WINNT=0x0602 \
  -I"$C/include" -I"$C/src" -I"$C/game" -I"$C/api" -c "$C/tools/waypoint_practice_test.c" -o "$X.o"
x86_64-w64-mingw32-g++ -o "$X" "$X.o" "$O"/obj/*.o "$D/lib/libz.a" -static -static-libgcc -static-libstdc++
rm -f "$X.o"
echo "linked $X"
