#!/bin/bash
# build_linux_player.sh -- the Linux x86-64 open player: builds/linux-player/OpenReflex/ (OpenReflex.x86_64, OpenReflex_Data/, ...).
# A cross build: it runs on Windows (Git Bash), macOS or Linux, wherever Unity 6000.6.1f1 has the "Linux Build Support (Mono)"
# module (Unity Hub > Installs > Add modules). The same steps as build_windows_player_win.sh:
#   the core     core/tools/build_linux.sh (zig cc, a fixed glibc; pip install ziglang) into builds/linux-core
#   the player   a staged copy of Unity/Reflex (builds/linux-stage/Reflex; the project is not touched and stays on its own build
#                target, the stage keeps its own Library), Unity
#                -batchmode OpenReflexBuild.BuildLinuxBatch. $REFLEX_UNITY names the editor (or a wrapper that takes its arguments).
#   ffmpeg       optional, beside the player (the in-level screens and menu videos): $REFLEX_FFMPEG_DIR = a ready "ffmpeg" folder
#                (ffmpeg, its libraries, LICENSE.txt), or BtbN's unpacked build under builds/thirdparty/ffmpeg-linux64
#                (ffmpeg-*-linux64-lgpl-shared-*). Without one the player uses the ffmpeg installed on the rider's system.
#   BUILT_FROM.txt beside the player
# No zip (when packaging, set the executable bits: a Windows disk does not keep them).
# Usage: core/tools/build_linux_player.sh
set -euo pipefail
R="$(cd "$(dirname "$0")/../.." && pwd)"
OUT="$R/builds/linux-player/OpenReflex"
STAGE="$R/builds/linux-stage/Reflex"
say() { echo "[linux-player] $*"; }
if command -v cygpath >/dev/null 2>&1; then np() { cygpath -w "$1"; }; else np() { echo "$1"; }; fi
case "$(uname -s)" in
  Darwin) UNITY_DEFAULT="/Applications/Unity/Hub/Editor/6000.6.1f1/Unity.app/Contents/MacOS/Unity";;
  Linux) UNITY_DEFAULT="$HOME/Unity/Hub/Editor/6000.6.1f1/Editor/Unity";;
  *) UNITY_DEFAULT="C:/Program Files/Unity/Hub/Editor/6000.6.1f1/Editor/Unity.exe";;
esac
UNITY="${REFLEX_UNITY:-$UNITY_DEFAULT}"

[ -f "$UNITY" ] || { say "no Unity at $UNITY (REFLEX_UNITY names another)"; exit 1; }

# ---- ffmpeg (checked first: before the long build)
FF=""; FFDIR="${REFLEX_FFMPEG_DIR:-}"
if [ -n "$FFDIR" ]; then
	[ -f "$FFDIR/ffmpeg" ] && [ -f "$FFDIR/LICENSE.txt" ] || { say "REFLEX_FFMPEG_DIR has no ffmpeg / LICENSE.txt: $FFDIR"; exit 1; }
else
	FF="$(ls -d "$R"/builds/thirdparty/ffmpeg-linux64/ffmpeg-*-linux64-lgpl-shared-* 2>/dev/null | head -1 || true)"
	[ -n "$FF" ] && [ -f "$FF/bin/ffmpeg" ] || FF=""
fi

# ---- the core
mkdir -p "$R/builds"
say "building the core (core/tools/build_linux.sh)"
bash "$R/core/tools/build_linux.sh" "$R/builds/linux-core" > "$R/builds/linux-core-build.log" 2>&1 \
	|| { tail -25 "$R/builds/linux-core-build.log"; say "the core build failed (builds/linux-core-build.log)"; exit 1; }
[ -f "$R/builds/linux-core/librxcore.so" ] || { say "no builds/linux-core/librxcore.so"; exit 1; }

# ---- the staged project
mkdir -p "$STAGE"
if command -v robocopy >/dev/null 2>&1; then
	# (the project's own top folders by full path: a bare name would also skip folders of that name under Assets)
	SRC="$(np "$R/Unity/Reflex")"; DST="$(np "$STAGE")"
	robocopy "$SRC" "$DST" //MIR //XD "$SRC\Temp" "$SRC\Logs" "$SRC\Builds" "$SRC\Library" "$SRC\Mods" "$DST\Library" "$DST\Temp" "$DST\Logs" //XJ //NFL //NDL //NJH //NJS //NP //R:1 //W:1 > /dev/null || [ $? -lt 8 ] || { say "staging the project failed"; exit 1; }
else
	rsync -a --delete --exclude /Temp --exclude /Logs --exclude /Builds --exclude /Library --exclude /Mods "$R/Unity/Reflex/" "$STAGE/"
fi
# ---- the player
rm -rf "$OUT"; mkdir -p "$R/builds/linux-player"
LOG="$R/builds/linux-player-build.log"; rm -f "$LOG"
say "building the player (Unity batch mode)"
REFLEX_RXCORE_PATH="$(np "$R/builds/linux-core/librxcore.so")" REFLEX_OPEN_PLAYER="$(np "$OUT/OpenReflex.x86_64")" \
	"$UNITY" -batchmode -nographics -quit -projectPath "$(np "$STAGE")" -buildTarget Linux64 \
	-executeMethod Reflex.Port.EditorTools.OpenReflexBuild.BuildLinuxBatch -logFile "$(np "$LOG")" || true
grep -q "\[open-build\] Succeeded" "$LOG" || { grep -E "error CS[0-9]+|\[open-build\]" "$LOG" | sort -u | head -40; say "BUILD FAILED (builds/linux-player-build.log)"; exit 1; }
[ -f "$OUT/OpenReflex.x86_64" ] || { say "no $OUT/OpenReflex.x86_64 after the build"; exit 1; }
rm -rf "$R"/builds/linux-player/OpenReflex/*_BackUpThisFolder_ButDontShipItWithYourGame "$R"/builds/linux-player/OpenReflex/*_BurstDebugInformation_DoNotShip
chmod +x "$OUT/OpenReflex.x86_64" 2>/dev/null || true

# ---- ffmpeg beside the player
# (links copied as the files they point to: the release package takes regular files only)
if [ -n "$FFDIR" ]; then mkdir -p "$OUT/ffmpeg"; cp -RL "$FFDIR"/. "$OUT/ffmpeg/"
elif [ -n "$FF" ]; then
	# BtbN's shared build: bin/ffmpeg needs lib/libav*.so.N. The program goes to ffmpeg/bin, each library once under its soname
	# (libavcodec.so.61, not the .so and .so.61.x.y links) to ffmpeg/lib, and ffmpeg/ffmpeg is a small script that runs it with
	# that folder on LD_LIBRARY_PATH (the game starts <client root>/ffmpeg/ffmpeg; a distro's ffmpeg libraries may be other versions).
	mkdir -p "$OUT/ffmpeg/bin" "$OUT/ffmpeg/lib"; cp -L "$FF"/bin/ffmpeg "$OUT/ffmpeg/bin/ffmpeg"
	find "$FF/lib" -maxdepth 1 -name 'lib*.so.*' | grep -E '\.so\.[0-9]+$' | while read -r lib; do cp -L "$lib" "$OUT/ffmpeg/lib/"; done
	[ -n "$(ls "$OUT/ffmpeg/lib")" ] || { say "ffmpeg: no lib*.so.N libraries in $FF/lib"; exit 1; }
	cat > "$OUT/ffmpeg/ffmpeg" <<'EOF'
#!/bin/sh
# OPEN REFLEX: runs the bundled ffmpeg (bin/ffmpeg) with its own libraries (lib/).
d="$(cd "$(dirname "$0")" && pwd)"
LD_LIBRARY_PATH="$d/lib${LD_LIBRARY_PATH:+:$LD_LIBRARY_PATH}" exec "$d/bin/ffmpeg" "$@"
EOF
	chmod +x "$OUT/ffmpeg/ffmpeg" "$OUT/ffmpeg/bin/ffmpeg"
	cp "$FF/LICENSE.txt" "$OUT/ffmpeg/LICENSE.txt"
	cat > "$OUT/ffmpeg/README.txt" <<EOF
FFmpeg $(basename "$FF") (LGPL v2.1 or later, shared libraries), unmodified, from https://github.com/BtbN/FFmpeg-Builds/releases.
OPEN REFLEX runs it as a separate program to decode the game's Bink videos (in-level video screens, menus).
FFmpeg's source code: https://ffmpeg.org/download.html (the build scripts: https://github.com/BtbN/FFmpeg-Builds).
FFmpeg is a trademark of Fabrice Bellard. See LICENSE.txt.
EOF
else say "ffmpeg: none beside the player (it uses the system's ffmpeg when one is installed)"; fi

# ---- what it was built from
git -C "$R" log --oneline -1 > "$OUT/BUILT_FROM.txt"
say "BUILT $OUT ($(cat "$OUT/BUILT_FROM.txt"))"
