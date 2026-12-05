#!/bin/bash
# Task 12 bench check: the Price Tails bridge feeding IdsWinV2 under Wine.
#   1. The bridge runs on Linux at 127.0.0.1:$PORT over the e2e store (.local/e2e/prices.db) and the
#      bench's symbols.DB. AS_OF makes it pretend the time is that (the quote must be from that day).
#   2. IdsWinV2 is pointed at it (Internet, 127.0.0.1, URL :$PORT/cgi-bin/cod3.pl, Reuters symbols);
#      the old values are put back on exit.
#   3. IdsTool tails-enable ticks "Enable DCOM Price Server" in the running program (it opens
#      View > DDE Setup through the menu command, ticks the box and closes the dialog).
#   4. The chart is drawn and screenshotted twice, 15 s apart (the server polls every 5 s).
# Needs: a bench where CHART ends on the PC's previous weekday (the program draws the bar only then;
# otherwise a dot at Last), e.g. restore C:\IDSWin, append MS,0002 up to that day with bde-smoke
# update, and set the system clock to a weekday (date -u -s; put it back afterwards). Plus e2e.sh's
# store. AS_OF must be within the quote's session for the bridge to answer.
# Pass: tails-enable ticks the box, the bridge log has "$REUTERS -> <price>", and the second
# screenshot shows a plain Low-High bar after the last stored day and the "Today" panel filled in.
set -euo pipefail
REPO=$(cd "$(dirname "$0")/../.." && pwd)
OUT=${OUT:-/tmp/tails}
PORT=${PORT:-18731}
AS_OF=${AS_OF:-}
CHART=${CHART:-"FTSE 100 Index (TO)"}
UPTO=${UPTO:-"12 04 2026"}
REUTERS=${REUTERS:-.FTSE}
STORE=${STORE:-$REPO/.local/e2e/prices.db}
C="$HOME/.wine/drive_c"
K='HKCU\Software\Investment Data Services\Charting Software\Version 2.0'
VALUES=("Use DDE or Internet" "DDEServerHostAddress" "DDEServerURL" "Symbols Type" "DCOM Server Machine")
export WINEDEBUG=-all DISPLAY=${DISPLAY:-:7}
fail() { echo "FAIL: $*"; exit 1; }
rm -rf "$OUT"; mkdir -p "$OUT"

if [ "${SKIP_BUILD:-0}" != 1 ]; then
  echo "== build"
  dotnet build "$REPO/src/IdsTool" -c Release -v q >/dev/null
  dotnet publish "$REPO/src/IdsTool" -c Release -r win-x86 --self-contained -p:PublishSingleFile=false \
    -o "$REPO/out/IdsTool" >/dev/null
  rm -rf "$C/IdsTool"; cp -a "$REPO/out/IdsTool" "$C/IdsTool"
fi

echo "== settings"
wineserver -k 2>/dev/null || true; sleep 1
for v in "${VALUES[@]}"; do
  wine reg query "$K" /v "$v" 2>/dev/null | tr -d '\r' | sed -n "s/^ *$v *REG_SZ *//p" > "$OUT/old-$v.txt" || true
done
BRIDGE_PID=""
restore() {
  [ -n "$BRIDGE_PID" ] && kill "$BRIDGE_PID" 2>/dev/null || true
  wineserver -k 2>/dev/null || true; sleep 1
  for v in "${VALUES[@]}"; do wine reg add "$K" /v "$v" /d "$(cat "$OUT/old-$v.txt")" /f >/dev/null; done
  echo "settings restored"
}
trap restore EXIT
wine reg add "$K" /v "Use DDE or Internet" /d Internet /f >/dev/null
wine reg add "$K" /v DDEServerHostAddress /d 127.0.0.1 /f >/dev/null
wine reg add "$K" /v DDEServerURL /d ":$PORT/cgi-bin/cod3.pl" /f >/dev/null
wine reg add "$K" /v "Symbols Type" /d Reuters /f >/dev/null
wine reg add "$K" /v "DCOM Server Machine" /d "" /f >/dev/null
(cd "$C/IDSWin" && wine ReutersPriceServer.exe /regserver) || fail "COM registration"

echo "== bridge"
args=(bridge --store "$STORE" --ids "$C/IDSWin" --port "$PORT" --verbose)
[ -n "$AS_OF" ] && args+=(--as-of "$AS_OF")
dotnet "$REPO/src/IdsTool/bin/Release/net10.0/IdsTool.dll" "${args[@]}" > "$OUT/bridge.log" 2>&1 &
BRIDGE_PID=$!
for _ in $(seq 1 30); do
  python3 -c "import socket; socket.create_connection(('127.0.0.1', $PORT), 1)" 2>/dev/null && break; sleep 1
done
python3 -c "import socket; socket.create_connection(('127.0.0.1', $PORT), 1)" || fail "bridge did not start"

echo "== IdsWinV2"
(cd "$C/IDSWin" && wine IdsWinV2.exe >/dev/null 2>&1 &)
W=""
for _ in $(seq 1 40); do sleep 1; W=$(xdotool search --name "IDS Group" 2>/dev/null | head -1); [ -n "$W" ] && break; done
[ -z "$W" ] && fail "IdsWinV2 window did not appear"
sleep 3; xdotool windowmove "$W" 0 0 windowsize "$W" 1280 900; sleep 2
# Wine cannot read another process's menu, so the "DDE Setup" command id is given (118 in this
# IdsWinV2.exe, seen with WINEDEBUG=+menu); on Windows tails-enable reads it from the menu.
(cd "$C/IdsTool" && wine IdsTool.exe tails-enable --menu-id "${MENU_ID:-118}") | tr -d '\r' | tee "$OUT/tails-enable.txt" || true
grep -qE "^Ticked|already ticked" "$OUT/tails-enable.txt" || fail "the box was not ticked"

echo "== chart"
read -r MM DD YYYY <<< "$UPTO"
REUSE=1 bash "$REPO/tests/wine/draw.sh" "$CHART" "$MM" "$DD" "$YYYY" "$OUT/chart-1.png" daily
sleep 15
import -window root "$OUT/chart-2.png"
# The tail can lie above the chart's drawn range: scroll up a little for a third look.
for _ in 1 2 3; do xdotool mousemove 1200 118 click 1; sleep 0.5; done; sleep 2
import -window root "$OUT/chart-3.png"
grep -F "Price Tails: $REUTERS -> " "$OUT/bridge.log" | grep -v nothing | tail -3 || fail "the bridge sent no price for $REUTERS"
echo "PASS (look at $OUT/chart-2.png and chart-3.png: a plain bar after the last stored day, and the Today panel)"
