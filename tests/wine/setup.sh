#!/bin/bash
# Setup bench run (setup spec 8): IDS Setup.exe on a clean Windows 10 (Wine reports Windows 10 Pro to programs).
#   1. Clean PC: no C:\IDSWin, no BDE, no IDS settings, nothing installed. The price store is kept, so the
#      first update writes from it instead of downloading everything again (set FRESH_STORE=1 to delete it too).
#   2. IDS Setup.exe from Downloads, Install: IDS unpacked, BDE installed with NET DIR in its config file,
#      the price helper registered, IDS's own defaults + Price Tails, autostart, shortcuts, Settings → Apps entry.
#   3. The first update finishes, rescaling the saved analyses on adjusted shares (fix B), and fills the folders
#      FTSE 100 now, FTSE 250 now and ETFs; IDS Charts answers
#      on 127.0.0.1:18732; IDS Charting puts its lock file in C:\IDSWin\NetDir, the tray app ticks
#      Enable DCOM Price Server, and charts are drawn.
#   4. Setup run again: Repair, no machine part, a marker file in C:\IDSWin kept.
#   5. Start again from the original IDS data: backup made, a file added to Shared is gone.
#   6. Uninstall (Settings → Apps): old Price Tails values back, Price Tails still 1, autostart, entry and
#      program folder gone, C:\IDSWin kept.
# Wine has no UAC, so the admin prompt itself is checked on a real PC (windows-setup/TESTING.md).
# Needs out/IDS Setup.exe (tools/build-setup.sh).
set -euo pipefail
REPO=$(cd "$(dirname "$0")/../.." && pwd)
OUT=${OUT:-/tmp/setup-bench}
export WINEDEBUG=-all DISPLAY=${DISPLAY:-:7}
C="$HOME/.wine/drive_c"
U="$C/users/$(whoami)"
DATA="$U/AppData/Local/IDS Price Service"
PROG="$U/AppData/Local/Programs/IDS Price Service"
BDE="$C/Program Files (x86)/Borland/Common Files/BDE"
K='HKCU\Software\Investment Data Services\Charting Software\Version 2.0'
UNINST='HKCU\Software\Microsoft\Windows\CurrentVersion\Uninstall\IDS Price Service'
SETUP="$REPO/out/IDS Setup.exe"
fail() { echo "FAIL: $*"; exit 1; }
[ -f "$SETUP" ] || fail "build it first: tools/build-setup.sh"
rm -rf "$OUT"; mkdir -p "$OUT"
pgrep -f "Xvfb $DISPLAY " >/dev/null || { (Xvfb "$DISPLAY" -screen 0 1280x1024x24 >/dev/null 2>&1 &); sleep 2; }
mkdir -p /run/user/0 && chmod 700 /run/user/0

window() {   # waits for the setup window, returns its id
  local w=""
  for _ in $(seq 1 60); do sleep 1; w=$(xdotool search --name "IDS Charting and IDS Price Service" 2>/dev/null | head -1 || true); [ -n "$w" ] && break; done
  [ -n "$w" ] || fail "the setup window did not appear"
  echo "$w"
}
shot() { import -window root "$OUT/$1.png"; }
# Clicks a point of the setup window, from its top-left corner (keys do not always reach it under Wine).
# The buttons sit 218 px down: the first (Install/Repair) at 40 px, "Start again…" at 165 px.
click() {
  local X Y WIDTH HEIGHT SCREEN WINDOW
  eval "$(xdotool getwindowgeometry --shell "$1")"
  xdotool mousemove $((X + $2)) $((Y + $3)) click 1
}
log() { cat "$DATA/logs/ids-price-service-$(date +%Y%m%d).log" 2>/dev/null || true; }   # no log yet today: empty
# whether this run's part of the log has a line matching an extended regex. grep -c reads to the end: grep -q
# would stop early, cutting off the pipe, which pipefail counts as a failure even when the line is there
has() { [ "$(log | tail -n +"$START_LINE" | grep -cE -- "$1" || true)" -gt 0 ]; }

echo "== 1. clean PC"
wineserver -k 2>/dev/null || true; sleep 1
rm -rf "$C/IDSWin" "$C/IDSWin.unpacking" "$C/Program Files (x86)/Borland" "$PROG" "$C/PDOXUSRS.NET"
[ "${FRESH_STORE:-0}" = 1 ] && rm -rf "$DATA"
rm -f "$DATA/logs/setup-machine.txt"
for key in 'HKLM\Software\Wow6432Node\Borland' 'HKLM\Software\Classes\Wow6432Node\CLSID\{040EB72F-A3CA-494E-ACA3-BC17525358A6}' \
           'HKCU\Software\Investment Data Services' "$UNINST"; do wine reg delete "$key" /f >/dev/null 2>&1 || true; done
wine reg delete 'HKCU\Software\Microsoft\Windows\CurrentVersion\Run' /v "IDS Price Service" /f >/dev/null 2>&1 || true
wine reg add 'HKCU\Software\Wine\AppDefaults\IdsWinV2.exe' /v Version /d winxp /f >/dev/null
mkdir -p "$U/Downloads"; cp "$SETUP" "$U/Downloads/"
START_LINE=$(($(log | wc -l) + 1))

echo "== 2. install"
(cd "$U/Downloads" && wine "IDS Setup.exe" >/dev/null 2>&1 &)
W=$(window); sleep 2; shot 2-setup
click "$W" 40 218
for _ in $(seq 1 60); do sleep 5; pgrep -f 'IdsPriceService.exe' >/dev/null && break; done
sleep 5; shot 2-done
grep -q '[^[:space:]]' "$DATA/logs/setup-machine.txt" 2>/dev/null && fail "machine part: $(cat "$DATA/logs/setup-machine.txt")"
[ -f "$C/IDSWin/IdsWinV2.exe" ] || fail "IDS Charting not unpacked"
[ -f "$C/IDSWin/_old_bde/IDAPI32.DLL" ] && [ ! -f "$C/IDSWin/IDAPI32.DLL" ] || fail "old engine files not moved aside"
[ -f "$BDE/IDAPI32.DLL" ] || fail "BDE not installed"
strings -n3 "$BDE/IDAPI32.CFG" | grep -q 'C:\\IDSWin\\NetDir' || fail "NET DIR not in BDE's config file"
wine reg query 'HKLM\Software\Wow6432Node\Borland\Database Engine\Settings\SYSTEM\INIT' /v SHAREDMEMLOCATION | tr -d '\r' | grep -q 5BDE || fail "shared memory setting"
wine reg query 'HKLM\Software\Classes\Wow6432Node\CLSID\{040EB72F-A3CA-494E-ACA3-BC17525358A6}\LocalServer32' | tr -d '\r' | grep -qi 'IDSWin\\ReutersPriceServer.exe' || fail "price helper not registered"
wine reg query "$K" | tr -d '\r' > "$OUT/ids-settings.txt"
grep -q 'DDEHighField *REG_SZ *HI' "$OUT/ids-settings.txt" || fail "IDS's own defaults missing"
grep -q 'DDEServerHostAddress *REG_SZ *127.0.0.1' "$OUT/ids-settings.txt" || fail "Price Tails not pointed at the service"
grep -q 'Price Tails *REG_DWORD *0x1' "$OUT/ids-settings.txt" || fail "Price Tails not 1"
wine reg query "$UNINST" /v UninstallString | tr -d '\r' | grep -q -- '--uninstall' || fail "no Settings → Apps entry"
wine reg query 'HKCU\Software\Microsoft\Windows\CurrentVersion\Run' /v "IDS Price Service" | tr -d '\r' | grep -q 'Programs\\IDS Price Service' || fail "autostart"
[ -f "$PROG/IdsPriceService.exe" ] && [ -f "$PROG/mapping.csv" ] && [ -f "$PROG/manual.html" ] || fail "program folder incomplete"
ls "$U/Desktop/IDS Charting.lnk" >/dev/null || fail "no desktop shortcut"

echo "== 3. first update and IDS Charting"
for _ in $(seq 1 180); do sleep 10; has "Sync done|Update failed|not the original" && break; done
log | tail -n +"$START_LINE" | grep -E "Sync done|Update failed|not the original|ERROR" | head -5
has "Sync done" || fail "the first update did not finish"
has "saved analyses rescaled by" || fail "no saved analysis was rescaled (fix B)"
curl -sf "http://127.0.0.1:18732/api/instruments?q=FTSE%20100" | grep -q '"symbol":"^FTSE"' || fail "IDS Charts does not answer on 127.0.0.1:18732"
curl -sf "http://127.0.0.1:18732/" | grep -q "IDS Charts" || fail "IDS Charts' page is not served"
# the IDS Charts shortcut finds this user's charts from charts.json: the port, and the id the page answers with
ID=$(python3 -c 'import json,sys; d=json.load(open(sys.argv[1])); assert d["Port"]==18732; print(d["Id"])' "$DATA/charts.json") \
  || fail "charts.json does not record IDS Charts on port 18732"
curl -sf "http://127.0.0.1:18732/api/instance" | grep -q "\"$ID\"" || fail "IDS Charts does not answer with the id in charts.json"
for _ in $(seq 1 30); do sleep 2; has "Sync done" && ! pgrep -f "BdeWrite" >/dev/null && break; done
# the folders follow the instruments: FTSE 100 now, FTSE 250 now and ETFs, one entry per member
for _ in $(seq 1 60); do sleep 5; has "Folders: [0-9]+ entries added|Folders could not" && break; done
log | tail -n +"$START_LINE" | grep -E "Folder" | head -5 || true
python3 -I - "$REPO/tools/paradox" "$C/IDSWin" <<'PY2' || fail "the folders FTSE 100 now, FTSE 250 now and ETFs"
import os, sys
sys.path.insert(0, sys.argv[1]); from px import Table
def path(*parts):
    p = sys.argv[2]
    for part in parts: p = os.path.join(p, next(x for x in os.listdir(p) if x.lower() == part.lower()))
    return p
folders = {r['Folder Name']: r['Folder Key'] for r in Table(path('private.V20', 'folders.DB')).records()}
rows = list(Table(path('private.V20', 'Analysis.DB')).records())
count = {n: sum(1 for r in rows if r['Folder Key'] == folders.get(n)) for n in ('FTSE 100 now', 'FTSE 250 now', 'ETFs')}
print('folder entries:', count)
assert count['FTSE 100 now'] >= 90 and count['FTSE 250 now'] >= 200 and count['ETFs'] >= 1, count
PY2
read -r MM DD YYYY <<< "$(date +'%m %d %Y')"
(cd "$C/IDSWin" && wine IdsWinV2.exe >/dev/null 2>&1 &)   # beside the running tray app (draw.sh without REUSE restarts Wine)
W=""; for _ in $(seq 1 40); do sleep 1; W=$(xdotool search --name "IDS Group" 2>/dev/null | head -1 || true); [ -n "$W" ] && break; done
[ -n "$W" ] || fail "IdsWinV2 window did not appear"
sleep 3; xdotool windowmove "$W" 0 0 windowsize "$W" 1280 900
sleep 25   # the tray app ticks Enable DCOM Price Server 10-15 s after IDS Charting appears
REUSE=1 bash "$REPO/tests/wine/draw.sh" "FTSE 100 Index (TO)" "$MM" "$DD" "$YYYY" "$OUT/3-ftse.png" daily
has "Live prices in IDS Charting: TurnedOn" || fail "the tray app did not tick Enable DCOM Price Server"
REUSE=1 bash "$REPO/tests/wine/draw.sh" "${NEWCOMER:-Halfords}" "$MM" "$DD" "$YYYY" "$OUT/3-newcomer.png" daily
[ -f "$C/IDSWin/NetDir/PDOXUSRS.NET" ] || fail "BDE's lock file is not in C:\\IDSWin\\NetDir"
[ -f "$C/PDOXUSRS.NET" ] && fail "BDE's lock file went to C:\\"
pkill -f IdsWinV2.exe || true; sleep 3

echo "== 4. setup again: repair"
echo keep > "$C/IDSWin/marker.txt"; rm -f "$DATA/logs/setup-machine.txt"
(cd "$U/Downloads" && wine "IDS Setup.exe" >/dev/null 2>&1 &)
W=$(window); sleep 2; shot 4-repair
click "$W" 40 218
sleep 20; shot 4-repaired
[ "$(log | tail -n +"$START_LINE" | grep -c 'Setup (user part) done in .*: 0 problems')" -ge 2 ] || fail "repair did not run"
[ -f "$DATA/logs/setup-machine.txt" ] && fail "the machine part ran although nothing was missing"
[ -f "$C/IDSWin/marker.txt" ] || fail "setup changed C:\\IDSWin"
pgrep -f 'IdsPriceService.exe' >/dev/null || fail "the tray app is not running after repair"
xdotool windowclose "$W" 2>/dev/null || true

echo "== 5. start again from the original IDS data"
SHARED=$(ls -d "$C/IDSWin/"[Ss]hared)
echo added > "$SHARED/added-later.txt"
NEWEST_BEFORE=$(ls "$DATA/backups" | sort | tail -1)   # the count stays at the cap (10 + the first) once full
(cd "$U/Downloads" && wine "IDS Setup.exe" >/dev/null 2>&1 &)
W=$(window); sleep 2
click "$W" 165 218; sleep 3; shot 5-confirm
D=$(xdotool search --name "IDS Charting and IDS Price Service" | grep -v "^$W\$" | tail -1)   # the confirmation box
[ -n "$D" ] || fail "no confirmation before starting again"
eval "$(xdotool getwindowgeometry --shell "$D")"; xdotool mousemove $((X + WIDTH / 2)) $((Y + 20)) click 1; xdotool key y
sleep 30; shot 5-done
[ -f "$SHARED/added-later.txt" ] && fail "Shared was not replaced"
[ "$(ls "$DATA/backups" | sort | tail -1)" != "$NEWEST_BEFORE" ] || fail "no backup before starting again"
xdotool windowclose "$W" 2>/dev/null || true

echo "== 6. uninstall"
(cd "$PROG" && wine IdsPriceService.exe --uninstall >/dev/null 2>&1 &)
sleep 15; shot 6-question; xdotool key Return; sleep 15
wine reg query "$K" | tr -d '\r' > "$OUT/ids-settings-after.txt"
grep -q '212.23.11.107' "$OUT/ids-settings-after.txt" || fail "IDS Charting's old Price Tails values are not back"
grep -q 'Price Tails *REG_DWORD *0x1' "$OUT/ids-settings-after.txt" || fail "Price Tails was removed"
wine reg query "$UNINST" >/dev/null 2>&1 && fail "the Settings → Apps entry is still there"
wine reg query 'HKCU\Software\Microsoft\Windows\CurrentVersion\Run' /v "IDS Price Service" >/dev/null 2>&1 && fail "still starts with Windows"
[ -d "$PROG" ] && fail "the program folder is still there"
[ -f "$C/IDSWin/IdsWinV2.exe" ] || fail "uninstall removed IDS Charting"
[ -f "$DATA/prices.db" ] || fail "the downloaded prices were deleted although the answer was No"
echo "PASS (screenshots in $OUT)"
