#!/bin/bash
# Task 10 end-to-end check: Yahoo -> store (Linux) -> classic tables through BDE (IdsTool under Wine)
# -> IdsWinV2 charts.
#   1. A fresh store on Linux: sync --backfill of a few instruments (needs Yahoo and Wikipedia).
#   2. A fresh C:\IDSWin (bench.sh); the store is copied in and IdsTool sync --backfill --ids runs
#      under Wine. The store is current, so nothing is fetched there.
#   3. Checks on the files: linked charts are contiguous, run to the store's last day and have no
#      cliff where the scaled IDS history meets the store (2003-09-01); new instruments have keys
#      in the store; one backup zip.
#   4. A second (daily) run changes nothing: no write, no second backup.
#   5. Screenshots in $OUT for a human: every chart must draw up to the last session.
set -euo pipefail
REPO=$(cd "$(dirname "$0")/../.." && pwd)
OUT=${OUT:-/tmp/e2e}
SYMS=${SYMS:-'^FTSE,BARC.L,RR.L,HFD.L,ISF.L'}
LINKED=${LINKED:-'MS,0002 LO,0001 LO,0748'}   # ^FTSE, BARC.L, RR.L (ratio 0.34: Yahoo adjusts for the 2020 rights issue)
C="$HOME/.wine/drive_c"
W="$REPO/.local/e2e"
export WINEDEBUG=-all DISPLAY=${DISPLAY:-:7}
fail() { echo "FAIL: $*" >&2; exit 1; }
rm -rf "$W" "$OUT"; mkdir -p "$W" "$OUT"

echo "== 1. store on Linux"
printf 'ISF.L, iShares Core FTSE 100 UCITS ETF\n' > "$W/etfs.txt"
dotnet build "$REPO/src/IdsTool" -c Release -v q >/dev/null
linux_tool() { dotnet "$REPO/src/IdsTool/bin/Release/net10.0/IdsTool.dll" "$@"; }
(cd "$REPO" && linux_tool sync --backfill --store "$W/prices.db" --etfs "$W/etfs.txt" --limit "$SYMS") \
  || fail "Linux sync"

echo "== 2. classic tables under Wine"
bash "$REPO/tests/wine/bench.sh" >/dev/null
dotnet publish "$REPO/src/IdsTool" -c Release -r win-x86 --self-contained -p:PublishSingleFile=false \
  -o "$REPO/out/IdsTool" >/dev/null
rm -rf "$C/IdsTool" "$C/e2e"; cp -a "$REPO/out/IdsTool" "$C/IdsTool"; mkdir -p "$C/e2e"
cp "$W/prices.db" "$W/etfs.txt" "$REPO/config/mapping.csv" "$C/e2e/"
wine_sync() {
  (cd "$C/IdsTool" && wine IdsTool.exe sync "$@" --ids 'C:\IDSWin' --store 'C:\e2e\prices.db' \
    --etfs 'C:\e2e\etfs.txt' --mapping 'C:\e2e\mapping.csv' --backups 'C:\e2e\backups' --limit "$SYMS")
}
wine_sync --backfill | tee "$OUT/wine-sync.txt" || fail "Wine sync"
grep -q "failed 0" "$OUT/wine-sync.txt" || fail "some instruments failed (see $OUT/wine-sync.txt)"

echo "== 3. checks"
series() { linux_tool series "$C/IDSWin" "$@"; }
for key in $LINKED; do series "$key" --from 2003-01-01 > "$OUT/series-${key/,/_}.txt"; done
python3 -I - "$OUT" "$C/e2e/prices.db" $LINKED <<'EOF' || fail "series checks"
import datetime as dt, sqlite3, sys
out, store, keys = sys.argv[1], sys.argv[2], sys.argv[3:]
db = sqlite3.connect(store)
for key in keys:
    last = db.execute("SELECT MAX(d.date) FROM daily d JOIN instruments i ON i.symbol = d.symbol WHERE i.ids_key = ?", (key,)).fetchone()[0]
    rows = [l.split() for l in open(f"{out}/series-{key.replace(',', '_')}.txt") if not l.startswith('#')]
    days = {dt.date.fromisoformat(d): (float(lo) + float(hi)) / 2 for d, lo, hi in rows}
    first, end = min(days), max(days)
    assert end.isoformat() == last, f"{key}: chart ends {end}, store {last}"
    gaps = [first + dt.timedelta(n) for n in range((end - first).days)
            if (first + dt.timedelta(n)).weekday() < 5 and first + dt.timedelta(n) not in days]
    assert not gaps, f"{key}: weekdays missing, e.g. {gaps[:3]}"
    join = days[dt.date(2003, 9, 1)] / days[dt.date(2003, 8, 29)] - 1
    oct6 = days[dt.date(2003, 10, 6)] / days[dt.date(2003, 10, 3)] - 1
    assert abs(join) < 0.10, f"{key}: cliff where the IDS history meets the store: {join:+.1%}"
    assert abs(oct6) < 0.10, f"{key}: cliff after the original data ends: {oct6:+.1%}"
    worst = max((abs(days[b] / days[a] - 1), b) for a, b in zip(sorted(days), sorted(days)[1:]))
    print(f"  {key}: {first} to {end}, join {join:+.2%}, 3->6 Oct {oct6:+.2%}, largest daily move {worst[0]:.1%} on {worst[1]}")
for sym, key, frm in db.execute("SELECT symbol, ids_key, history_from FROM instruments ORDER BY symbol"):
    assert key, f"{sym}: no IDS key in the store"
    print(f"  {sym} -> {key} (store history from {frm})")
EOF
for key in $(python3 -I -c "import sqlite3,sys; print(' '.join(r[0] for r in sqlite3.connect(sys.argv[1]).execute(\"SELECT ids_key FROM instruments WHERE ids_key LIKE 'LO,2%'\")))" "$C/e2e/prices.db"); do
  series "$key" | head -1
done
[ "$(ls "$C/e2e/backups" | wc -l)" = 1 ] || fail "expected one backup zip, got: $(ls "$C/e2e/backups")"

echo "== 4. second run changes nothing"
before=$(stat -c %Y "$C/IDSWin/shared/History.DB")
wine_sync | tee "$OUT/wine-sync-2.txt" || fail "second Wine sync"
[ "$(stat -c %Y "$C/IDSWin/shared/History.DB")" = "$before" ] || fail "History.DB was written again"
[ "$(ls "$C/e2e/backups" | wc -l)" = 1 ] || fail "the second run made a backup"

echo "== 5. screenshots"
today=$(date +"%m %d %Y")
bash "$REPO/tests/wine/draw.sh" "FTSE 100 Index (TO)" 12 31 2003 "$OUT/ftse-2003-daily.png" daily
bash "$REPO/tests/wine/draw.sh" "FTSE 100 Index (TO)" $today "$OUT/ftse-monthly.png" monthly
bash "$REPO/tests/wine/draw.sh" "Barclays Bank PLC (TO)" 12 31 2003 "$OUT/barclays-2003-daily.png" daily
bash "$REPO/tests/wine/draw.sh" "Barclays Bank PLC (TO)" $today "$OUT/barclays-daily.png" daily
bash "$REPO/tests/wine/draw.sh" "Rolls Royce Plc (To)" 12 31 2003 "$OUT/rr-2003-daily.png" daily
bash "$REPO/tests/wine/draw.sh" "Halfords" $today "$OUT/halfords-daily.png" daily
bash "$REPO/tests/wine/draw.sh" "iShares Core FTSE 100" $today "$OUT/isf-daily.png" daily
wineserver -k 2>/dev/null || true
echo "PASS (look at the screenshots in $OUT: each chart must draw up to the last session, with no step in Sep-Oct 2003)"
