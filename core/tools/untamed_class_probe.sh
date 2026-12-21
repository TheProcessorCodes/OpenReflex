#!/bin/bash
# untamed_class_probe.sh <core build dir> -- builds core/tools/untamed_class_probe.c against a built Windows core (the directory
# core/tools/build_windows.sh wrote: rxcore.dll + librxcore.dll.a), with the cross GCC, into that directory (the exe runs beside its DLL).
# The probe uses rx_api.h only. Run it from Git Bash / cmd in that directory:
#   ./untamed_class_probe.exe "<launcher>/game files" truck 3600                                     the stock Pro 2
#   UX_PHYS=ux_trophy.bxml UX_RADIUS=1.71,1.71 ./untamed_class_probe.exe "<game files>" truck 3600   with a generated file (class 12)
#   ./untamed_class_probe.exe "<game files>" buggy 3600 ; UX_PHYS=ux_buggy.bxml UX_RADIUS=1.59,1.68 ... buggy 3600
set -eu
C=$(cd "$(dirname "$0")/.." && pwd); O=${1:?the core build dir (rxcore.dll)}
[ -f "$O/rxcore.dll" ] || { echo "no rxcore.dll in $O (core/tools/build_windows.sh first)" >&2; exit 2; }
LIB="$O/librxcore.dll.a"; [ -f "$LIB" ] || LIB="$O/rxcore.dll"
x86_64-w64-mingw32-gcc -std=c11 -O1 -Wall -Wextra -I"$C/include" "$C/tools/untamed_class_probe.c" "$LIB" -lm -o "$O/untamed_class_probe.exe"
echo "$O/untamed_class_probe.exe"
