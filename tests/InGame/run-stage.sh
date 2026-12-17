#!/bin/bash
# Runs ONE probe stage in a KSP copy and collects its screenshots. Stops only the KSP process it started (by PID).
#   KSP_TEST_DIR=~/bdnukes/ksp-full LAUNCH_CMD="bash ~/bdnukes/ksp-full-launch.sh" tests/InGame/run-stage.sh W "0.001;0.03 0.09 0.3" [wait-seconds]
# stage: a probe stage name (B = expired nuclear round, W = world damage); arg2: text for ClaudeTest/wd.txt (stage W)
set -u
exec 9>"$HOME/bdnukes/ksp-full.lock"; flock 9      # one KSP test run at a time (shared with other agents)
HERE="$(cd "$(dirname "$0")" && pwd)"
[ -n "${PRE_HOOK:-}" ] && bash -c "$PRE_HOOK"      # runs once we hold the lock and the game is idle (e.g. install a freshly built DLL)
KSP="${KSP_TEST_DIR:?set KSP_TEST_DIR to a KSP copy}"
LAUNCH_CMD="${LAUNCH_CMD:?set LAUNCH_CMD}"
STAGE="${1:?stage}"; WD="${2:-}"; WAIT="${3:-600}"
export PATH="$HOME/.dotnet:$PATH"
STATUS_HOOK="${STATUS_HOOK:-}"; hook() { [ -n "$STATUS_HOOK" ] && $STATUS_HOOK "$1" >/dev/null 2>&1; true; }
pids() { ps -eo pid,comm | awk '$2 ~ /^KSP_x64/ {print $1}' | sort; }
OUT="$HERE/out/stage-$STAGE-$(date +%Y%m%d-%H%M%S)"; mkdir -p "$OUT" "$KSP/ClaudeTest" "$KSP/GameData/ClaudeTest/Plugins" "$KSP/saves/Claude-Test"
LOG="$KSP/ClaudeTest/run.log"; : > "$LOG"
build() { dotnet build "$HERE/$1/$1.csproj" -c Release -p:KSPDir="$KSP" -p:UseSharedCompilation=false -o "$HERE/obj-out/$1" 9>&- 2>&1 | grep -E "error CS"; }   # no compiler server holding the lock
for proj in loader probe; do out=$(build $proj); [ -n "$out" ] && { echo "build of $proj failed:"; echo "$out" | head -5; exit 1; }; done
cp "$HERE/obj-out/loader/ClaudeTest.dll" "$KSP/GameData/ClaudeTest/Plugins/"; cp "$HERE/obj-out/probe/ClaudeProbe.dll" "$KSP/ClaudeTest/probe.dll"
echo game > "$KSP/ClaudeTest/quality.txt"; [ -n "$WD" ] && echo "$WD" > "$KSP/ClaudeTest/wd.txt"; [ "$STAGE" = M ] && [ -n "$WD" ] && echo "$WD" > "$KSP/ClaudeTest/matrix.txt"
cp "${SAVE_SRC:-$HERE/saves/land.sfs}" "$KSP/saves/Claude-Test/persistent.sfs"; [ -n "${ODIN_LIST:-}" ] && printf "%s\n" "$ODIN_LIST" > "$KSP/ClaudeTest/odin.txt"
before="$(pids)"
echo "L:Claude-Test:persistent:${LOAD_VESSEL:-Observation probe}" > "$KSP/ClaudeTest/stage.txt"; touch "$KSP/ClaudeTest/run.txt"
hook tests
( cd "$KSP"; setsid bash -c "$LAUNCH_CMD" 9>&- >/dev/null 2>&1 & )   # the game must not inherit the lock (it would keep it after this script ends)
for i in $(seq 1 240); do grep -q "loading Claude-Test/persistent" "$LOG" && break; sleep 5; done
sleep 60
echo "$STAGE" > "$KSP/ClaudeTest/stage.txt"; touch "$KSP/ClaudeTest/run.txt"
for i in $(seq 1 $((WAIT/5))); do grep -q "DONE" "$LOG" && break; sleep 5; done
sleep 3
for p in $(comm -13 <(echo "$before") <(pids)); do kill "$p"; done; sleep 6
mv "$KSP"/ClaudeTest/*.png "$OUT/" 2>/dev/null; cp "$LOG" "$OUT/run.log"; cp "$KSP/KSP.log" "$OUT/KSP.log" 2>/dev/null
hook flash; hook working
echo "done: $OUT"
