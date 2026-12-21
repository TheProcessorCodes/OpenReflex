#!/bin/bash
# build_linux.sh [out dir (builds/linux-core)] -- the OPEN REFLEX core for Linux x86-64: <out>/librxcore.so.
# The same sources, per-file defines and exactness flags as core/build.sh (macOS) and tools/build_windows.sh.
#
# Compiler: zig cc (clang with its own glibc stubs), so the build runs the same on Linux, macOS and Windows (Git Bash) and the
# library is tied to one glibc version whatever the build machine has: RX_LINUX_GLIBC (default 2.31: Ubuntu 20.04, Debian 11,
# SteamOS 3, the Steam Runtime 3). A plain clang on a current distro would bind newer symbols (glibc 2.38's __isoc23_strtol ...).
#   zig      $ZIG, else `zig` on the PATH, else the pip package (pip install ziglang: python -m ziglang)
#   zlib     built from source into the library (zig ships no libz; a static one keeps the library free of distro packages):
#            $ZLIB_SRC = an unpacked zlib source folder, else builds/thirdparty/zlib-1.3.1 (downloaded from zlib.net once, checked)
#   python   $PYTHON, else python3 / python (tools/gen_fnsig.py, tools/linux_core_elf.py)
# RX_BUILD_JOBS bounds compiler concurrency (default: the processor count). Objects are rebuilt when their source, any header or
# the flags changed.
#
# Session reset (src/rx_reset.h): after compiling, the core objects' .data / .bss sections are renamed rxdata / rxbss
# (tools/linux_core_elf.py), so the reset records the core's statics and not zlib's or libc's. The C++ files (the F80 library) are
# built like the Windows ones (no exceptions, no RTTI, no thread-safe statics) and the library is linked as C: no libstdc++ / libc++.
set -euo pipefail
ROOT="$(cd "$(dirname "$0")/.." && pwd)"
OUT="${1:-$ROOT/../builds/linux-core}"; mkdir -p "$OUT/obj" "$OUT/gen" "$OUT/zobj"; OUT="$(cd "$OUT" && pwd)"
GLIBC="${RX_LINUX_GLIBC:-2.31}"; TARGET="x86_64-linux-gnu.$GLIBC"
say() { echo "[linux-core] $*"; }
# a path as the compiler (a Windows program under Git Bash) reads it
if command -v cygpath >/dev/null 2>&1; then WINDOWS=1; np() { cygpath -m "$1"; }; else WINDOWS=0; np() { echo "$1"; }; fi

# ---- tools
PY=()
for c in "${PYTHON:-}" python3 python; do
  [ -n "$c" ] && "$c" -c "import sys; sys.exit(sys.version_info < (3, 8))" >/dev/null 2>&1 && { PY=("$c"); break; }
done
[ ${#PY[@]} -gt 0 ] || { say "no Python 3 found (set PYTHON)"; exit 2; }
if [ -n "${ZIG:-}" ]; then Z=("$ZIG")
elif command -v zig >/dev/null 2>&1; then Z=(zig)
elif "${PY[@]}" -c "import ziglang" >/dev/null 2>&1; then
  Z=("$("${PY[@]}" -c "import ziglang, os; print(os.path.join(os.path.dirname(ziglang.__file__), 'zig').replace(os.sep, '/'))")")
else say "no zig found: pip install ziglang (or set ZIG to a zig executable)"; exit 2; fi
ZIGVER="$("${Z[@]}" version)"
case "${RX_BUILD_JOBS:-}" in
  '') JOBS="$(nproc 2>/dev/null || getconf _NPROCESSORS_ONLN 2>/dev/null || echo 4)";;
  *[!0-9]*|0) say "RX_BUILD_JOBS must be a positive integer"; exit 2;;
  *) JOBS="$RX_BUILD_JOBS";;
esac

# ---- zlib source
ZLIB="${ZLIB_SRC:-$ROOT/../builds/thirdparty/zlib-1.3.1}"
if [ ! -f "$ZLIB/zlib.h" ]; then
  [ -z "${ZLIB_SRC:-}" ] || { say "ZLIB_SRC has no zlib.h: $ZLIB_SRC"; exit 2; }
  mkdir -p "$ROOT/../builds/thirdparty"; TAR="$ROOT/../builds/thirdparty/zlib-1.3.1.tar.gz"
  say "downloading zlib 1.3.1"
  curl -fsSL -o "$TAR.tmp" https://zlib.net/fossils/zlib-1.3.1.tar.gz || curl -fsSL -o "$TAR.tmp" https://github.com/madler/zlib/releases/download/v1.3.1/zlib-1.3.1.tar.gz
  got="$("${PY[@]}" -c "import hashlib,sys; print(hashlib.sha256(open(sys.argv[1],'rb').read()).hexdigest())" "$(np "$TAR.tmp")")"
  [ "$got" = 9a93b2b7dfdac77ceba5a558a580e74667dd6fede4585b91eefb60f03b72df23 ] || { say "zlib-1.3.1.tar.gz has an unexpected SHA-256 ($got)"; rm -f "$TAR.tmp"; exit 1; }
  mv -f "$TAR.tmp" "$TAR"; tar -xzf "$TAR" -C "$ROOT/../builds/thirdparty"
  [ -f "$ZLIB/zlib.h" ] || { say "zlib did not unpack to $ZLIB"; exit 1; }
fi
ZLIB="$(cd "$ZLIB" && pwd)"

cd "$ROOT"; source tools/native_tu_flags.sh
# one core function per original address (rx_fn aborts at start otherwise), as build.sh
dup=$(grep -ho "RX_FUNCTION(0x[0-9a-fA-F]*" game/*.c 2>/dev/null | sed 's/.*(0x//' | tr 'A-F' 'a-f' | sort | uniq -d || true)
[ -z "$dup" ] || { for a in $dup; do echo "duplicate RX_FUNCTION 0x$a: $(grep -li "RX_FUNCTION(0x$a" game/*.c | tr '\n' ' ')"; done; exit 1; }

# -UNDEBUG, -fno-sanitize=undefined: zig cc's own defaults at -O2 that plain clang does not have (asserts stay, as in every other build)
# -D_DEFAULT_SOURCE: -std=c11 hides the POSIX declarations the core uses (sigaction, clock_gettime, MAP_ANON ...). Not _GNU_SOURCE:
# its math.h declares fmul / fadd / fdiv ..., names the game code uses itself
COMMON=(-target "$TARGET" -march=x86_64 -O2 -Wall -Wextra -Wno-comment -fno-fast-math -ffp-contract=off -fwrapv -fno-strict-aliasing
        -fvisibility=hidden -fPIC -fno-common -UNDEBUG -fno-sanitize=undefined -D_DEFAULT_SOURCE)
CFLAGS=(-std=c11 "${COMMON[@]}" -Iinclude -Isrc -Igame -isystem "$(np "$ZLIB")")
CXXFLAGS=(-std=c++17 "${COMMON[@]}" -fno-exceptions -fno-rtti -fno-threadsafe-statics -Iinclude -Isrc)
ZFLAGS=(-std=c11 "${COMMON[@]}" -w -D_LARGEFILE64_SOURCE=1 -DHAVE_HIDDEN -I"$(np "$ZLIB")")

stamp="zig $ZIGVER ${CFLAGS[*]} | ${CXXFLAGS[*]} | $(cat tools/native_tu_flags.tsv tools/native_tu_flags.sh tools/linux_core_elf.py tools/build_linux.sh | cksum)"
if [ "$(cat "$OUT/obj/flags.txt" 2>/dev/null || true)" != "$stamp" ]; then
  rm -f "$OUT"/obj/*.o "$OUT"/zobj/*.o
  echo "$stamp" > "$OUT/obj/flags.txt"
fi

# the preprocessor for gen_fnsig.py: one executable (a .cmd on Windows, where Python's shutil.which must find it)
if [ $WINDOWS = 1 ]; then
  line="@"; for a in "${Z[@]}"; do line="$line\"$a\" "; done
  printf '%scc -target %s -D_DEFAULT_SOURCE %%*\r\n' "$line" "$TARGET" > "$OUT/zcc.cmd"; FNSIG_CC="$(cygpath -w "$OUT/zcc.cmd")"
else
  { printf '#!/bin/sh\nexec'; for a in "${Z[@]}"; do printf ' "%s"' "$a"; done; printf ' cc -target %s -D_DEFAULT_SOURCE "$@"\n' "$TARGET"; } > "$OUT/zcc"
  chmod +x "$OUT/zcc"; FNSIG_CC="$OUT/zcc"
fi
RX_FNSIG_CC="$FNSIG_CC" "${PY[@]}" tools/gen_fnsig.py "$(np "$OUT/gen/rx_fnsig.c")" --strict

# the newest hand-written header or embedded data: an object older than it is rebuilt
dep="$("${PY[@]}" -c "
import pathlib
files = [p for d in ('include', 'src', 'game', 'api', 'data') for p in pathlib.Path(d).rglob('*') if p.suffix in ('.h', '.inc')]
print(max(files, key=lambda p: p.stat().st_mtime).as_posix())")"

NOUT="$(np "$OUT")"; nobj() { echo "$NOUT${1#"$OUT"}"; }   # an object's path for the compiler (one cygpath call, not one per object)
OBJS=(); ZOBJS=(); pids=(); built=0
wait_batch() { local failed=0 p; for p in ${pids[@]+"${pids[@]}"}; do wait "$p" || failed=1; done; pids=(); [ $failed = 0 ] || { say "compile failed (logs: $OUT/obj/*.log)"; exit 1; }; }
compile() {   # <source> <object> <cc | c++> <flags...>
  local source=$1 object=$2 driver=$3; shift 3
  if ! "${Z[@]}" "$driver" "$@" -c -o "$(nobj "$object")" "$source" > "$object.log" 2>&1; then echo "FAILED $source"; tail -30 "$object.log"; return 1; fi
}
for f in src/*.c game/*.c api/*.c "$OUT/gen/rx_fnsig.c" src/*.cpp src/f80/*.cpp; do
  [ -f "$f" ] || continue
  case "$f" in "$OUT"/*) o="$OUT/obj/gen_rx_fnsig_c.o"; src="$(np "$f")";; *) o="$OUT/obj/$(echo "$f" | tr '/.' '__').o"; src="$f";; esac
  OBJS+=("$o")
  [ -f "$o" ] && [ ! "$f" -nt "$o" ] && [ ! "$dep" -nt "$o" ] && continue
  rx_native_tu_flags "$f"
  case "$f" in
    *.cpp) compile "$src" "$o" c++ "${CXXFLAGS[@]}" & ;;
    *) compile "$src" "$o" cc "${CFLAGS[@]}" ${RX_NATIVE_TU_FLAGS[@]+"${RX_NATIVE_TU_FLAGS[@]}"} & ;;
  esac
  pids+=($!); built=$((built + 1))
  if [ ${#pids[@]} -ge "$JOBS" ]; then wait_batch; fi
done
for n in adler32 crc32 deflate infback inffast inflate inftrees trees zutil compress uncompr gzclose gzlib gzread gzwrite; do
  o="$OUT/zobj/$n.o"; ZOBJS+=("$o")
  [ -f "$o" ] && continue
  compile "$(np "$ZLIB/$n.c")" "$o" cc "${ZFLAGS[@]}" & pids+=($!)
  if [ ${#pids[@]} -ge "$JOBS" ]; then wait_batch; fi
done
wait_batch
say "$built of ${#OBJS[@]} core object(s) compiled (zig $ZIGVER, $TARGET)"

# ---- the core's statics into rxdata / rxbss, then the link (object lists as files: a Windows command line stops at 32 KB)
printf '%s\n' "${OBJS[@]}" > "$OUT/objs.list"
for x in "${OBJS[@]}"; do echo "$NOUT${x#"$OUT"}"; done > "$OUT/core-objs.txt"
"${PY[@]}" tools/linux_core_elf.py rename "@$NOUT/core-objs.txt"
for x in "${OBJS[@]}" "${ZOBJS[@]}"; do echo "\"$NOUT${x#"$OUT"}\""; done > "$OUT/link.rsp"
rm -rf "$OUT/link"; mkdir -p "$OUT/link"
# -Bsymbolic: the library's own calls to its exports never go through another image (two copies are loaded: the arena image)
# -z defs: nothing undefined (a C++ runtime call would show here); no soname: each loaded copy is its own image
( cd "$OUT" && "${Z[@]}" cc -target "$TARGET" -march=x86_64 -shared -o link/librxcore.so @link.rsp -lm -lpthread -ldl \
    -Wl,-Bsymbolic -Wl,-z,defs ${RX_LINK_EXTRA:-} ) > "$OUT/link.log" 2>&1 || { tail -35 "$OUT/link.log"; say "link failed ($OUT/link.log)"; exit 1; }
"${PY[@]}" tools/linux_core_elf.py check "$(np "$OUT/link/librxcore.so")" "$GLIBC" > "$OUT/check.txt" || { cat "$OUT/check.txt"; exit 1; }
mv -f "$OUT/link/librxcore.so" "$OUT/librxcore.so"; rmdir "$OUT/link"
say "$(sed "s|.*librxcore.so: ||" "$OUT/check.txt")"
echo "built $OUT/librxcore.so"
