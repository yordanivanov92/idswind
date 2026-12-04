#!/bin/bash
# Spike S2 integration check: write the classic database THROUGH BDE (x86 .NET under Wine).
#   1. app closed: update FTSE (MS,0002), insert RR.L as a new LO instrument, re-read both by
#      primary key through BDE, re-read the files on Linux, and draw the new chart in IdsWinV2.
#   2. app open:   the same writes while IdsWinV2 has the tables open; the rows must be on disk
#      at once (DbiSaveChanges) and survive killing the app; a fresh IdsWinV2 must find the new
#      instrument by name.
# Needs the bench (bench.sh) and network access to Yahoo the first time (the JSON is cached in
# .local/smoke). Screenshots go to $OUT (default /tmp/bde-smoke) for a human to look at.
set -euo pipefail
REPO=$(cd "$(dirname "$0")/../.." && pwd)
OUT=${OUT:-/tmp/bde-smoke}
C="$HOME/.wine/drive_c"
export WINEDEBUG=-all DISPLAY=${DISPLAY:-:7}
mkdir -p "$OUT" "$REPO/.local/smoke" "$C/smoke"

UA='Mozilla/5.0 (Windows NT 10.0; Win64; x64)'
fetch() {  # fetch <symbol> <period1> <file>
  [ -s "$REPO/.local/smoke/$3" ] || curl -sf -A "$UA" -o "$REPO/.local/smoke/$3" \
    "https://query1.finance.yahoo.com/v8/finance/chart/$1?period1=$2&period2=$(date +%s)&interval=1d&events=split"
  cp "$REPO/.local/smoke/$3" "$C/smoke/$3"
}
fetch '%5EFTSE' "$(date -d 2003-10-04 +%s)" ftse.json
fetch 'RR.L' "$(date -d '1 year ago' +%s)" rr.json

dotnet publish "$REPO/src/IdsTool" -c Release -r win-x86 --self-contained -p:PublishSingleFile=false \
  -o "$REPO/out/IdsTool" >/dev/null
rm -rf "$C/IdsTool"; cp -a "$REPO/out/IdsTool" "$C/IdsTool"

tool() { (cd "$C/IdsTool" && wine IdsTool.exe "$@"); }
fail() { echo "FAIL: $*" >&2; exit 1; }

check_disk() {  # rows must be in every table file, read without BDE
  python3 -I - "$REPO/tools/paradox" "$C/IDSWin" <<'EOF' || fail "files on disk ($1)"
import os, sys
sys.path.insert(0, sys.argv[1]); from px import Table
root = sys.argv[2]
def path(*parts):
    p = root
    for part in parts:
        p = os.path.join(p, next(x for x in os.listdir(p) if x.lower() == part.lower()))
    return p
def rows(table, key, value, *dirs):
    return [r for r in Table(path(*dirs, table)).records() if r.get(key) == value]
h = rows('History.DB', 'Market', 'MS,0002', 'Shared')[0]
assert str(h['Updated']) > '2003-10-03', ('FTSE not updated', h['Updated'])
assert len(rows('History.DB', 'Market', 'LO,2589', 'Shared')) == 1, 'History row missing'
for t in ('LO_DATA.DB', 'Category.DB', 'ItemList.DB'):
    assert len(rows(t, 'Market', 'LO,2589', 'Shared')) == 1, t + ' row missing'
assert len(rows('symbols.DB', 'IDSKey', 'LO,2589', 'Private.V20')) == 1, 'symbols row missing'
print('  files on disk: OK')
EOF
}

writes() {
  tool bde-smoke update 'C:\IDSWin' MS,0002 'C:\smoke\ftse.json' || fail "update"
  tool bde-smoke insert 'C:\IDSWin' RR.L "Rolls-Royce Holdings Smoke" 'C:\smoke\rr.json' | tee "$OUT/insert.txt" || fail "insert"
  grep -q "as LO,2589 slot 1889" "$OUT/insert.txt" || fail "unexpected key/slot (expected LO,2589 slot 1889)"
}

echo "== 1. IdsWinV2 closed"
bash "$REPO/tests/wine/bench.sh" >/dev/null
writes
tool bde-smoke verify 'C:\IDSWin' MS,0002 373 LO,2589 1889 || fail "BDE read-back"
check_disk closed
bash "$REPO/tests/wine/draw.sh" "Rolls-Royce Holdings Smoke" $(date +"%m %d %Y") "$OUT/1-new-daily.png" daily
bash "$REPO/tests/wine/draw.sh" "FTSE 100 Index (TO)" $(date +"%m %d %Y") "$OUT/1-ftse-monthly.png" monthly
wineserver -k 2>/dev/null || true

echo "== 2. IdsWinV2 open during the writes, then killed"
bash "$REPO/tests/wine/bench.sh" >/dev/null
bash "$REPO/tests/wine/draw.sh" "FTSE 100 Index (TO)" 10 03 2003 "$OUT/2-before.png" daily
pgrep -f IdsWinV2.exe >/dev/null || fail "IdsWinV2 is not running"
writes
check_disk "app open"
wineserver -k 2>/dev/null || true; sleep 1
check_disk "after killing the app"
tool bde-smoke verify 'C:\IDSWin' MS,0002 373 LO,2589 1889 || fail "BDE read-back after kill"
bash "$REPO/tests/wine/draw.sh" "Rolls-Royce Holdings Smoke" $(date +"%m %d %Y") "$OUT/2-new-after-kill.png" daily
wineserver -k 2>/dev/null || true

echo "PASS (look at the screenshots in $OUT: each new chart must show 'Rolls-Royce Holdings Smoke' up to the cached JSON's last day)"
