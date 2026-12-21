#!/bin/bash
# build_windows_player_win.sh -- the Windows x64 open player built ON WINDOWS (Git Bash + WSL): builds/windows-player/OpenReflex/.
# The same steps as build_windows_player.sh (the macOS host's), with this machine's tools:
#   the core     core/tools/build_windows.sh under WSL (Ubuntu with mingw-w64 make python3; the public README's "Building on Windows"),
#                into builds/windows-core. The MinGW zlib: $REFLEX_WINDOWS_DEPS (a WSL path), default builds/windows/plugin/deps
#                (where the README's step 3 installs it).
#                Compiler: gcc (RX_WIN_CC=gcc: the MinGW-w64 GCC alone, build_windows.sh's fallback toolchain), unless RX_WIN_CC says
#                clang. The macOS host builds with Homebrew's LLVM clang (about 1.4x faster code, bit-identical results); Ubuntu's
#                clang 21 does not compile against Ubuntu's MinGW-w64 headers as build_windows.sh sets it up (vadefs.h:
#                __gnuc_va_list; its libstdc++ headers are in another place too), so clang is not the default here.
#   the player   a staged copy of Unity/Reflex (builds/windows-stage/Reflex; the project is not touched, the stage keeps its own
#                Library), Unity 6000.6.1f1 -batchmode
#                OpenReflexBuild.BuildWindowsBatch
#   ffmpeg       the LGPL ffmpeg beside the player (the in-level screens): BtbN's unpacked build under builds/thirdparty/ffmpeg-win64
#                (as build_windows_player.sh), or $REFLEX_FFMPEG_DIR = a ready "ffmpeg" folder (ffmpeg.exe, its DLLs, LICENSE.txt,
#                README.txt: an installed player's), copied as it is
#   BUILT_FROM.txt beside the player
# No zip. Usage: core/tools/build_windows_player_win.sh
set -euo pipefail
R="$(cd "$(dirname "$0")/../.." && pwd)"
UNITY="${REFLEX_UNITY:-C:/Program Files/Unity/Hub/Editor/6000.6.1f1/Editor/Unity.exe}"
OUT="$R/builds/windows-player/OpenReflex"
STAGE="$R/builds/windows-stage/Reflex"
DISTRO="${REFLEX_WSL_DISTRO:-Ubuntu}"
say() { echo "[windows-player] $*"; }
wslpath_of() { local w; w="$(cygpath -m "$1")"; echo "/mnt/$(echo "${w:0:1}" | tr 'A-Z' 'a-z')${w:2}"; }

[ -f "$UNITY" ] || { say "no Unity at $UNITY (REFLEX_UNITY names another)"; exit 1; }

# ---- ffmpeg (checked first: before the long build)
FF=""; FFDIR="${REFLEX_FFMPEG_DIR:-}"
if [ -n "$FFDIR" ]; then
	[ -f "$FFDIR/ffmpeg.exe" ] && [ -f "$FFDIR/LICENSE.txt" ] || { say "REFLEX_FFMPEG_DIR has no ffmpeg.exe / LICENSE.txt: $FFDIR"; exit 1; }
else
	FF="$(ls -d "$R"/builds/thirdparty/ffmpeg-win64/ffmpeg-*-win64-lgpl-shared-* 2>/dev/null | head -1 || true)"
	[ -n "$FF" ] && [ -f "$FF/bin/ffmpeg.exe" ] || { say "missing the LGPL ffmpeg: unpack BtbN's build under builds/thirdparty/ffmpeg-win64 (build_windows_player.sh's header), or set REFLEX_FFMPEG_DIR to a ready ffmpeg folder"; exit 1; }
fi

# ---- the core (WSL)
WR="$(wslpath_of "$R")"
CC="${RX_WIN_CC:-gcc}"
mkdir -p "$R/builds"
say "building the core in WSL ($DISTRO, $CC)"
MSYS_NO_PATHCONV=1 wsl.exe -d "$DISTRO" -- bash -c "cd '$WR' && RX_WIN_CC=$CC RX_WIN_LLVM=\"\${RX_WIN_LLVM:-${RX_WIN_LLVM:-/usr/bin}}\" RX_BUILD_JOBS=\"\${RX_BUILD_JOBS:-\$(nproc)}\" bash core/tools/build_windows.sh '$WR/builds/windows-core' \"${REFLEX_WINDOWS_DEPS:-$WR/builds/windows/plugin/deps}\"" > "$R/builds/windows-core-build.log" 2>&1 \
	|| { tail -25 "$R/builds/windows-core-build.log"; say "the core build failed (builds/windows-core-build.log)"; exit 1; }
[ -f "$R/builds/windows-core/rxcore.dll" ] || { say "no builds/windows-core/rxcore.dll"; exit 1; }

# ---- the staged project
mkdir -p "$STAGE"
# (the project's own top folders by full path: a bare name would also skip folders of that name under Assets; //XJ: the Mods
# folder may be a junction to a player's Mods)
SRC="$(cygpath -w "$R/Unity/Reflex")"; DST="$(cygpath -w "$STAGE")"
robocopy "$SRC" "$DST" //MIR //XD "$SRC\Temp" "$SRC\Logs" "$SRC\Builds" "$SRC\Library" "$SRC\Mods" "$DST\Library" "$DST\Temp" "$DST\Logs" //XJ //NFL //NDL //NJH //NJS //NP //R:1 //W:1 > /dev/null || [ $? -lt 8 ] || { say "staging the project failed"; exit 1; }
# ---- the player
rm -rf "$OUT"; mkdir -p "$R/builds/windows-player"
LOG="$R/builds/windows-player-build.log"; rm -f "$LOG"
say "building the player (Unity batch mode)"
REFLEX_RXCORE_PATH="$(cygpath -w "$R/builds/windows-core/rxcore.dll")" REFLEX_OPEN_PLAYER="$(cygpath -w "$OUT/OpenReflex.exe")" \
	"$UNITY" -batchmode -nographics -quit -projectPath "$(cygpath -w "$STAGE")" \
	-executeMethod Reflex.Port.EditorTools.OpenReflexBuild.BuildWindowsBatch -logFile "$(cygpath -w "$LOG")" || true
grep -q "\[open-build\] Succeeded" "$LOG" || { grep -E "error CS[0-9]+" "$LOG" | sort -u | head -40; say "BUILD FAILED (builds/windows-player-build.log)"; exit 1; }
[ -f "$OUT/OpenReflex.exe" ] || { say "no $OUT/OpenReflex.exe after the build"; exit 1; }

# ---- ffmpeg beside the player
mkdir -p "$OUT/ffmpeg"
if [ -n "$FFDIR" ]; then cp "$FFDIR"/* "$OUT/ffmpeg/"
else
	cp "$FF"/bin/ffmpeg.exe "$FF"/bin/*.dll "$OUT/ffmpeg/"
	cp "$FF/LICENSE.txt" "$OUT/ffmpeg/LICENSE.txt"
	cat > "$OUT/ffmpeg/README.txt" <<EOF
FFmpeg $(basename "$FF") (LGPL v2.1 or later, shared libraries), unmodified, from https://github.com/BtbN/FFmpeg-Builds/releases.
OPEN REFLEX runs it as a separate program to decode the game's Bink videos (in-level video screens, menus).
FFmpeg's source code: https://ffmpeg.org/download.html (the build scripts: https://github.com/BtbN/FFmpeg-Builds).
FFmpeg is a trademark of Fabrice Bellard. See LICENSE.txt.
EOF
fi

# ---- what it was built from
git -C "$R" log --oneline -1 > "$OUT/BUILT_FROM.txt"
say "BUILT $OUT ($(cat "$OUT/BUILT_FROM.txt"); core: $CC)"
