#!/bin/bash
# Task 13 bench run: the tray app installed and run under Wine, as on the Windows 11 PC.
#   1. A fresh C:\IDSWin (bench.sh) and no IDS Price Service data (first run).
#   2. install-price-service.bat's steps: copy to Program Files (x86), register ReutersPriceServer,
#      IdsPriceService.exe --install (Price Tails settings + autostart).
#   3. The tray app runs its first update: the whole universe, backfilled into the store and the
#      classic tables (about 360 instruments; 10-20 minutes).
#   4. IdsWinV2 is started: the tray app ticks "Enable DCOM Price Server" by itself; charts are drawn.
#   5. --uninstall puts the old Price Tails settings back and removes the autostart.
# Wine cannot read IdsWinV2's menu, so settings.json gives the DDE Setup command id (118).
# Pass: the log ends the run without a problem, every check below passes, and the screenshots in $OUT
# show FTSE, Barclays, a FTSE 250 newcomer and ISF drawn to the last session.
set -euo pipefail
REPO=$(cd "$(dirname "$0")/../.." && pwd)
OUT=${OUT:-/tmp/service}
C="$HOME/.wine/drive_c"
APP="$C/Program Files (x86)/IDS Price Service"
DATA="$C/users/$(whoami)/AppData/Local/IDS Price Service"
K='HKCU\Software\Investment Data Services\Charting Software\Version 2.0'
export WINEDEBUG=-all DISPLAY=${DISPLAY:-:7}
fail() { echo "FAIL: $*"; exit 1; }
rm -rf "$OUT"; mkdir -p "$OUT"

echo "== 1. fresh bench"
bash "$REPO/tests/wine/bench.sh" >/dev/null
rm -rf "$DATA" "$APP"; mkdir -p "$DATA"
printf '{ "DdeSetupMenuId": 118 }\n' > "$DATA/settings.json"
if [ "${SKIP_BUILD:-0}" != 1 ]; then
  dotnet publish "$REPO/src/IdsPriceService" -c Release -r win-x86 --self-contained -p:PublishSingleFile=false \
    -o "$REPO/out/IdsPriceService" >/dev/null
fi

echo "== 2. install"
mkdir -p "$APP"; cp -a "$REPO/out/IdsPriceService/." "$APP/"
(cd "$C/IDSWin" && wine ReutersPriceServer.exe /regserver)
(cd "$APP" && wine IdsPriceService.exe --install) || fail "--install"
wine reg query "$K" | tr -d '\r' | grep -E "Use DDE|DDEServer|Symbols Type|DDEPostData" | tee "$OUT/registry.txt"
grep -q "Internet" "$OUT/registry.txt" && grep -q ":18731/cgi-bin/cod3.pl" "$OUT/registry.txt" || fail "Price Tails settings"
wine reg query "$K\\IdsPriceServiceBackup" | tr -d '\r' | grep -q "212.23.11.107" || fail "no backup of the old settings"
wine reg query 'HKCU\Software\Microsoft\Windows\CurrentVersion\Run' /v "IDS Price Service" | tr -d '\r' | grep -q IdsPriceService.exe \
  || fail "autostart"

echo "== 3. first update (tray app)"
(cd "$APP" && wine IdsPriceService.exe >/dev/null 2>&1 &)
LOG="$DATA/logs/ids-price-service-$(date +%Y%m%d).log"
for _ in $(seq 1 180); do   # up to 30 minutes
  sleep 10
  grep -qE "Sync done|Update failed|stopped unexpectedly" "$LOG" 2>/dev/null && break
done
sleep 5
cp "$LOG" "$OUT/service.log"
grep -E "Sync done|Update failed|stopped unexpectedly|ERROR" "$OUT/service.log" | head -20
grep -q "Sync done" "$OUT/service.log" || fail "the first update did not finish"
grep -q "Backup of the IDS tables" "$OUT/service.log" || fail "no backup before writing"
ls "$DATA/backups" | tee "$OUT/backups.txt"

echo "== 4. IDS Charting"
(cd "$C/IDSWin" && wine IdsWinV2.exe >/dev/null 2>&1 &)
for _ in $(seq 1 40); do sleep 1; W=$(xdotool search --name "IDS Group" 2>/dev/null | head -1 || true); [ -n "$W" ] && break; done
[ -z "${W:-}" ] && fail "IdsWinV2 window did not appear"
sleep 3; xdotool windowmove "$W" 0 0 windowsize "$W" 1280 900
sleep 25   # the tray app ticks the box 10-15 s after IdsWinV2 appears
cp "$LOG" "$OUT/service.log"
grep "Live prices in IDS Charting" "$OUT/service.log" | tail -1
grep -q "Live prices in IDS Charting: TurnedOn" "$OUT/service.log" || fail "the tray app did not tick Enable DCOM Price Server"
read -r MM DD YYYY <<< "$(date +'%m %d %Y')"
REUSE=1 bash "$REPO/tests/wine/draw.sh" "FTSE 100 Index (TO)" "$MM" "$DD" "$YYYY" "$OUT/ftse.png" daily
REUSE=1 bash "$REPO/tests/wine/draw.sh" "Barclays Bank PLC (TO)" "$MM" "$DD" "$YYYY" "$OUT/barclays.png" daily
REUSE=1 bash "$REPO/tests/wine/draw.sh" "${NEWCOMER:-Halfords}" "$MM" "$DD" "$YYYY" "$OUT/newcomer.png" daily
REUSE=1 bash "$REPO/tests/wine/draw.sh" "iShares Core FTSE 100" "$MM" "$DD" "$YYYY" "$OUT/isf.png" daily

echo "== 5. uninstall"
pkill -f IdsWinV2.exe || true; pkill -f IdsPriceService.exe || true; pkill -f ReutersPriceServer.exe || true; sleep 3
(cd "$APP" && wine IdsPriceService.exe --uninstall) || fail "--uninstall"
wine reg query "$K" | tr -d '\r' | grep -E "DDEServerHostAddress|DDEServerURL|Use DDE" | tee "$OUT/registry-after.txt"
grep -q "212.23.11.107" "$OUT/registry-after.txt" || fail "the old Price Tails settings are not back"
wine reg query "$K\\IdsPriceServiceBackup" >/dev/null 2>&1 && fail "the backup subkey is still there"
wine reg query 'HKCU\Software\Microsoft\Windows\CurrentVersion\Run' /v "IDS Price Service" >/dev/null 2>&1 && fail "still starts with Windows"
echo "PASS (look at the screenshots in $OUT)"
