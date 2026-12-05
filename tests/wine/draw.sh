#!/bin/bash
# Opens a chart in IdsWinV2 on the bench and screenshots it.
# usage: draw.sh "<approx chart name>" <MM> <DD> <YYYY> <out.png> [daily|weekly|monthly]
# The "Display Upto" date field takes month, day, year (Wine's US locale).
# REUSE=1 drives an IdsWinV2 that is already running instead of restarting it.
set -uo pipefail
NAME=$1 MM=$2 DD=$3 YYYY=$4 OUT=$5 PERIOD=${6:-daily}
export DISPLAY=${DISPLAY:-:7} WINEDEBUG=-all
if [ "${REUSE:-0}" != 1 ]; then
  wineserver -k 2>/dev/null; sleep 1
  cd "$HOME/.wine/drive_c/IDSWin" && (wine IdsWinV2.exe >/dev/null 2>&1 &)
fi
W=""
for i in $(seq 1 40); do sleep 1; W=$(xdotool search --name "IDS Group" 2>/dev/null | head -1); [ -n "$W" ] && break; done
[ -z "$W" ] && { echo "IdsWinV2 window did not appear" >&2; exit 1; }
if [ "${REUSE:-0}" != 1 ]; then sleep 3; xdotool windowmove "$W" 0 0 windowsize "$W" 1280 900; sleep 2; fi
xdotool windowactivate --sync "$W" 2>/dev/null; sleep 0.5
xdotool mousemove 612 47 click 1; sleep 0.5
xdotool type --delay 150 "$MM"; xdotool key Right; xdotool type --delay 150 "$DD"; xdotool key Right
xdotool type --delay 150 "$YYYY"; xdotool key Tab; sleep 1
case $PERIOD in weekly) Y=88;; monthly) Y=105;; *) Y=72;; esac
xdotool mousemove 504 43 click 1; sleep 1; xdotool mousemove 490 $Y click 1; sleep 1
xdotool mousemove 230 47 click 1; sleep 0.5; xdotool type --delay 80 "$NAME"; xdotool key Return; sleep 2
xdotool mousemove 215 71 click 1; sleep 1; xdotool mousemove 48 41 click 1; sleep 6
import -window root "$OUT"
