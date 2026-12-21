#!/bin/bash
# linux_core_test.sh <librxcore.so> <install root> [sessions] [race frames] -- builds tools/linux_core_test.c with the system's C
# compiler and runs it (Linux only; on Windows run it inside WSL). The library is the one tools/build_linux.sh built; the install
# root is an imported "game files" folder. The test and the copy it loads go to a temporary folder.
set -euo pipefail
C="$(cd "$(dirname "$0")/.." && pwd)"
LIB="${1:?the library (builds/linux-core/librxcore.so)}"; ROOT="${2:?the install root (a game files folder)}"; shift 2
[ "$(uname -s)" = Linux ] || { echo "linux_core_test.sh runs on Linux (inside WSL on Windows)"; exit 2; }
T="$(mktemp -d)"; trap 'rm -rf "$T"' EXIT
cp "$LIB" "$T/librxcore.so"   # (a local copy: loading from a Windows drive under WSL is slow)
${CC:-cc} -std=c11 -D_DEFAULT_SOURCE -O1 -Wall -I"$C/include" "$C/tools/linux_core_test.c" -ldl -o "$T/linux_core_test"
"$T/linux_core_test" "$T/librxcore.so" "$ROOT" "$@"
