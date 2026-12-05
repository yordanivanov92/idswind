#!/bin/bash
# Rebuilds the Wine test bench: Wine + BDE 5.2 + IdsWinV2 with the client's ORIGINAL data.
# Idempotent. Resets C:\IDSWin from .local/idswin every run (throw-away copy).
#   .local/idswin               extracted idswin.zip (client data, never committed)
#   .local/bde52.exe            BDE 5.2 installer
#   .local/bde-snapshot/        BDE files + registry from a finished install (see snapshot-bde.sh)
set -euo pipefail
REPO=$(cd "$(dirname "$0")/../.." && pwd)
LOCAL="$REPO/.local"
export WINEDEBUG=-all DISPLAY=${DISPLAY:-:7}
C="$HOME/.wine/drive_c"
BDE="$C/Program Files (x86)/Borland/Common Files/BDE"

missing=0
for c in wine wine64 Xvfb xdotool import; do command -v "$c" >/dev/null || missing=1; done
if [ $missing = 1 ]; then
  dpkg --add-architecture i386 || true
  apt-get update -qq && apt-get install -y -qq wine wine64 wine32 xvfb xdotool imagemagick
fi

# Ubuntu's Wine keeps its server socket here; without it wineserver dies with "free(): invalid pointer".
mkdir -p /run/user/0 && chmod 700 /run/user/0

if ! pgrep -f "Xvfb $DISPLAY " >/dev/null; then
  (Xvfb "$DISPLAY" -screen 0 1280x1024x24 >/dev/null 2>&1 &)
  sleep 2
fi

[ -d "$C" ] || wineboot -i >/dev/null 2>&1
wineserver -k 2>/dev/null || true

if [ ! -f "$BDE/IDAPI32.DLL" ]; then
  if [ -f "$LOCAL/bde-snapshot/borland.tgz" ]; then
    mkdir -p "$C/Program Files (x86)/Borland"
    tar -C "$C/Program Files (x86)/Borland" -xzf "$LOCAL/bde-snapshot/borland.tgz"
    cp "$LOCAL/bde-snapshot/bde.reg" "$C/bde.reg"
    wine regedit /S 'C:\bde.reg'
  else
    echo "BDE is not installed. Run:  wine $LOCAL/bde52.exe  (accept the defaults), then tests/wine/snapshot-bde.sh" >&2
    exit 1
  fi
fi

rm -rf "$C/IDSWin"
cp -a "$LOCAL/idswin" "$C/IDSWin"
mkdir -p "$C/IDSWin/_old_bde" "$C/IDSWin/NetDir"
for f in IDAPI32.DLL IDPDX32.DLL IDR20009.DLL BLW32.DLL; do
  [ -f "$C/IDSWin/$f" ] && mv "$C/IDSWin/$f" "$C/IDSWin/_old_bde/"
done

K='HKCU\Software\Investment Data Services\Charting Software\Version 2.0'
wine reg add "$K" /v "Price Tails" /t REG_DWORD /d 1 /f >/dev/null
wine reg add 'HKCU\Software\Wine\AppDefaults\IdsWinV2.exe' /v Version /d winxp /f >/dev/null
wineserver -w
echo "bench ready: C:\\IDSWin reset from .local/idswin, DISPLAY=$DISPLAY"
