#!/bin/bash
# Fires every distinct warhead yield in air, on land and in the water, and screenshots each cloud at the blast, +5, +30, +60 and +90 s.
#
#   KSP_TEST_DIR=/path/to/ksp-copy tests/InGame/run-matrix.sh [land|air|water ...] [-- kt kt ...]
#
# Needs: a KSP 1.12.5 copy with BDArmory Plus, Harmony and ModuleManager (use a COPY: it writes saves/Claude-Test and
# GameData/ClaudeTest), the BDNukes build under test installed in it, dotnet, python3 + Pillow, and a way to start the game
# (LAUNCH_CMD, default: steam via KSP_LAUNCH="steam -applaunch 220200"). The game must not already be running.
# Output: tests/InGame/out/<timestamp>/{<env>-<kt>kt.png, index.html, run.log}. About 2 min per yield and environment.
set -u
HERE="$(cd "$(dirname "$0")" && pwd)"
KSP="${KSP_TEST_DIR:?set KSP_TEST_DIR to a KSP copy}"
LAUNCH_CMD="${LAUNCH_CMD:-steam -applaunch 220200}"
STATUS_HOOK="${STATUS_HOOK:-}"   # optional command called with: flash | working | needs (e.g. status lights)
hook() { [ -n "$STATUS_HOOK" ] && $STATUS_HOOK "$1" >/dev/null 2>&1; true; }
QUALITY="${QUALITY:-game}"   # game = the install's own BDNukes settings (adaptive quality on); full = full resolution, 128 steps
export PATH="$HOME/.dotnet:$PATH"
ENVS=(); KTS=()
while [ $# -gt 0 ]; do [ "$1" = "--" ] && { shift; KTS=("$@"); break; }; ENVS+=("$1"); shift; done
[ ${#ENVS[@]} -eq 0 ] && ENVS=(land air water)
# default: five key weapons, small to huge (override with "-- kt kt ...", or ALL=1 for every yield in the part cfgs)
#   M29 Davy Crockett 0.02, Little Boy 15, Minuteman III ICBM 300, nuclear railgun 1 Mt, Tsar Bomba 50 Mt
[ ${#KTS[@]} -eq 0 ] && KTS=(0.02 15 300 1000 50000)
[ -z "${ALL:-}" ] || mapfile -t KTS < <("$HERE/yields.sh" | cut -f2 | sort -g -u)
pgrep -f "[K]SP_x64" >/dev/null && { echo "KSP is already running; close it first"; exit 1; }
OUT="$HERE/out/$(date +%Y%m%d-%H%M%S)"; mkdir -p "$OUT" "$KSP/ClaudeTest" "$KSP/GameData/ClaudeTest/Plugins" "$KSP/saves/Claude-Test"
LOG="$KSP/ClaudeTest/run.log"; : > "$LOG"

build() { dotnet build "$HERE/$1/$1.csproj" -c Release -p:KSPDir="$KSP" -o "$HERE/obj-out/$1" 2>&1 | grep -E "error|Error\(s\)"; }
for proj in loader probe; do out=$(build $proj); echo "$out" | grep -q "error CS" && { echo "build of $proj failed:"; echo "$out" | head -5; exit 1; }; done
cp "$HERE/obj-out/loader/ClaudeTest.dll" "$KSP/GameData/ClaudeTest/Plugins/"
cp "$HERE/obj-out/probe/ClaudeProbe.dll" "$KSP/ClaudeTest/probe.dll"
echo "$QUALITY" > "$KSP/ClaudeTest/quality.txt"

echo "yields (kt): ${KTS[*]}" | tee -a "$OUT/run.log"
hook flash; hook working
cp "$HERE/saves/land.sfs" "$KSP/saves/Claude-Test/persistent.sfs"
echo "${ENVS[*]};${KTS[*]}" > "$KSP/ClaudeTest/matrix.txt"
echo "L:Claude-Test:persistent:Observation probe" > "$KSP/ClaudeTest/stage.txt"; touch "$KSP/ClaudeTest/run.txt"
( cd "$KSP"; setsid bash -c "$LAUNCH_CMD" >/dev/null 2>&1 & )
# one session for everything: the loader loads the save, then we queue the matrix stage once the flight scene is up
for i in $(seq 1 240); do grep -q "loading Claude-Test/persistent" "$LOG" && break; sleep 5; done
sleep 60
echo M > "$KSP/ClaudeTest/stage.txt"; touch "$KSP/ClaudeTest/run.txt"
for i in $(seq 1 4000); do grep -q "MDONE" "$LOG" && break; sleep 5; done
for p in $(pgrep -f "[K]SP_x64"); do kill "$p"; done; sleep 8
mv "$KSP"/ClaudeTest/m-*.png "$OUT/" 2>/dev/null; cp "$LOG" "$OUT/run.log"
python3 "$HERE/report.py" "$OUT" "$HERE/yields.sh"
hook flash; hook needs
echo "done: $OUT/index.html"
