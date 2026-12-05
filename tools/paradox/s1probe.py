"""Spike S1 probe: extend one IDS instrument with Yahoo daily data by writing the Paradox
files DIRECTLY (no BDE). Only for throw-away copies on the Wine bench; never the client's data.

usage: python3 -I s1probe.py IDSROOT KEY YAHOO_CHART_JSON [options]
  --keep-days N / --keep-weeks N / --keep-months N   periods left in each 30-slot window (default 10)
  --empty-window          window starts after the last data (keep = 0 for all three)
  --pad-months            monthly main block followed by 30 zero pairs + a 4-byte zero tail
  --factor F              overwrite History.Factor
  --upto YYYY-MM-DD       ignore Yahoo bars after this date

It only touches non-indexed fields (secondary indexes are on Title and Slot), so the
.PX/.XG files stay valid. New blobs are appended to the .MB as single-blob (type 2) blocks.
"""
import argparse, datetime as dt, json, os, struct, sys

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from px import Table  # noqa: E402

ONE = dt.date(1, 1, 1)


def weekdays_from(start, n):
    out, d = [], start
    while len(out) < n:
        if d.weekday() < 5:
            out.append(d)
        d += dt.timedelta(1)
    return out


def next_weekday(d):
    d += dt.timedelta(1)
    while d.weekday() > 4:
        d += dt.timedelta(1)
    return d


def monday(d):
    return d - dt.timedelta(d.weekday())


def month_key(d):
    f = dt.date(d.year, d.month, 1)
    while f.weekday() > 4:
        f += dt.timedelta(1)
    return f


def add_months(d, n):
    y, m = divmod(d.month - 1 + n, 12)
    return month_key(dt.date(d.year + y, m + 1, 1))


def pairs(b):
    return [struct.unpack_from('<ii', b, i * 8) for i in range(len(b) // 8)] if b else []


def enc_pairs(ps):
    return b''.join(struct.pack('<ii', lo, hi) for lo, hi in ps)


def enc_date(d):
    return struct.pack('>I', ((d - ONE).days + 1) ^ 0x80000000)


def enc_double(v):
    b = bytearray(struct.pack('>d', v))
    if v >= 0:
        b[0] |= 0x80
    else:
        b = bytearray(x ^ 0xFF for x in b)
    return bytes(b)


def find_record(t, key):
    blk = t.firstblk
    while blk:
        bo = t.hdrsize + (blk - 1) * t.blksize
        nxt, _, add = struct.unpack_from('<HHh', t.d, bo)
        n = add // t.recsize + 1 if add >= 0 else 0
        for i in range(n):
            r = bo + 6 + i * t.recsize
            if t.d[r:r + 7].split(b'\0')[0].decode() == key:
                return r
        blk = nxt
    raise KeyError(key)


def field_offsets(t):
    offs, p = {}, 0
    for typ, sz, name in t.fields:
        offs[name] = (p, sz, typ)
        p += sz
    return offs


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument('root'); ap.add_argument('key'); ap.add_argument('yahoo')
    ap.add_argument('--keep-days', type=int, default=10)
    ap.add_argument('--keep-weeks', type=int, default=10)
    ap.add_argument('--keep-months', type=int, default=10)
    ap.add_argument('--empty-window', action='store_true')
    ap.add_argument('--pad-months', action='store_true')
    ap.add_argument('--factor', type=float)
    ap.add_argument('--upto')
    a = ap.parse_args()
    if a.empty_window:
        a.keep_days = a.keep_weeks = a.keep_months = 0

    shared = os.path.join(a.root, 'shared') if os.path.isdir(os.path.join(a.root, 'shared')) else os.path.join(a.root, 'Shared')
    hist_path = os.path.join(shared, 'History.DB')
    data_path = os.path.join(shared, a.key[:2] + '_DATA.DB')
    H, Dt = Table(hist_path), Table(data_path)
    h = next(r for r in H.records() if r['Market'] == a.key)
    d = next(r for r in Dt.records() if r['Market'] == a.key)

    # old daily series: main block from Started, then the non-zero window slots
    main = pairs(d['Days'])
    dates = weekdays_from(h['Started'], len(main))
    series = list(zip(dates, main))
    for day, p in zip(weekdays_from(h['Daily from'], 30), pairs(h['Days'])):
        if p != (0, 0):
            series.append((day, p))
    last_old = series[-1][0]

    # Yahoo daily after the old data, weekday-filled (holidays repeat the previous pair)
    r = json.load(open(a.yahoo))['chart']['result'][0]
    q = r['indicators']['quote'][0]
    upto = dt.date.fromisoformat(a.upto) if a.upto else dt.date.max
    new = {}
    for i, ts in enumerate(r['timestamp']):
        lo, hi = q['low'][i], q['high'][i]
        if lo is None or hi is None:
            continue
        day = (dt.datetime.fromtimestamp(ts, dt.UTC) + dt.timedelta(hours=1)).date()  # 07:00/08:00Z -> London date
        if last_old < day <= upto and day.weekday() < 5:
            new[day] = (round(lo * 10000), round(hi * 10000))
    prev = series[-1][1]
    day = next_weekday(last_old)
    last_new = max(new)
    while day <= last_new:
        prev = new.get(day, prev)
        series.append((day, prev))
        day = next_weekday(day)

    # weekly / monthly from daily (matches the original blobs exactly, see S1 notes)
    def agg(keyf):
        out = {}
        for day, (lo, hi) in series:
            if (lo, hi) == (0, 0):
                continue
            k = keyf(day)
            o = out.get(k)
            out[k] = (min(o[0], lo), max(o[1], hi)) if o else (lo, hi)
        return out
    W, M = agg(monday), agg(month_key)

    def layout(keys_from_start, values, keep, step):
        """keys_from_start: every period key from the start; returns main pairs, window from, window pairs."""
        last = max(values)
        idx_last = keys_from_start.index(last)
        wfrom_idx = idx_last + 1 - keep
        main_pairs = [values.get(k, (0, 0)) for k in keys_from_start[:wfrom_idx]]
        wfrom = keys_from_start[wfrom_idx] if wfrom_idx < len(keys_from_start) else step(keys_from_start[-1], 1)
        window = [values.get(step(wfrom, i), (0, 0)) for i in range(30)]
        return main_pairs, wfrom, step(wfrom, 29), window

    daily_vals = {day: p for day, p in series}
    dkeys = [day for day, _ in series]
    dmain, dfrom, dupto, dwin = layout(dkeys, daily_vals, a.keep_days,
                                       lambda s, n: weekdays_from(s, n + 1)[-1])
    wkeys, k = [], monday(h['Started'])
    while k <= max(W):
        wkeys.append(k); k += dt.timedelta(7)
    wmain, wfrom, wupto, wwin = layout(wkeys, W, a.keep_weeks, lambda s, n: s + dt.timedelta(7 * n))
    mkeys, k = [], month_key(h['Started'])
    while k <= max(M):
        mkeys.append(k); k = add_months(k, 1)
    mmain, mfrom, mupto, mwin = layout(mkeys, M, a.keep_months, add_months)

    days_blob, weeks_blob = enc_pairs(dmain), enc_pairs(wmain)
    months_blob = enc_pairs(mmain) + (enc_pairs([(0, 0)] * 30) + b'\0' * 4 if a.pad_months else b'')

    vals = [(day, p) for day, p in series if p != (0, 0)]
    hi_day, hi_p = max(vals, key=lambda x: x[1][1])
    lo_day, lo_p = min(vals, key=lambda x: x[1][0])

    # ---- write the data table: append blobs to .MB, repoint the record ----
    mb_path = os.path.splitext(data_path)[0] + '.MB'
    mb = bytearray(open(mb_path, 'rb').read())
    db = bytearray(open(data_path, 'rb').read())
    rec = find_record(Dt, a.key)
    offs = field_offsets(Dt)
    for name, blob in (('Days', days_blob), ('Weeks', weeks_blob), ('Months', months_blob)):
        start = len(mb)
        assert start % 4096 == 0
        chunks = (9 + len(blob) + 4095) // 4096
        block = bytes([2]) + struct.pack('<HIH', chunks, len(blob), 1) + blob
        mb += block + b'\0' * (chunks * 4096 - len(block))
        p, sz, _ = offs[name]
        leader = (blob + b'\0' * sz)[:sz - 10]
        db[rec + p: rec + p + sz] = leader + struct.pack('<IIH', start | 0xFF, len(blob), 1)
    open(mb_path, 'wb').write(mb)
    open(data_path, 'wb').write(db)

    # ---- write the History row (windows are stored inline in the 240-byte leader) ----
    hd = bytearray(open(hist_path, 'rb').read())
    rec = find_record(H, a.key)
    offs = field_offsets(H)

    def put(name, raw):
        p, sz, _ = offs[name]
        assert len(raw) == sz, (name, len(raw), sz)
        hd[rec + p: rec + p + sz] = raw

    def inline_blob(name, b):
        p, sz, _ = offs[name]
        put(name, b.ljust(sz - 10, b'\0') + struct.pack('<IIH', 0, len(b), 0))

    put('Updated', enc_date(series[-1][0]))
    put('Highest price', enc_double(hi_p[1] / 10000)); put('Highest date', enc_date(hi_day))
    put('Lowest price', enc_double(lo_p[0] / 10000)); put('Lowest date', enc_date(lo_day))
    put('Daily from', enc_date(dfrom)); put('Daily upto', enc_date(dupto)); inline_blob('Days', enc_pairs(dwin))
    put('Weekly from', enc_date(wfrom)); put('Weekly upto', enc_date(wupto)); inline_blob('Weeks', enc_pairs(wwin))
    put('Monthly from', enc_date(mfrom)); put('Monthly upto', enc_date(mupto)); inline_blob('Months', enc_pairs(mwin))
    if a.factor is not None:
        put('Factor', enc_double(a.factor))
    open(hist_path, 'wb').write(hd)

    print(f"{a.key}: daily main {len(dmain)} to {dkeys[len(dmain)-1] if dmain else '-'}, window {dfrom}..{dupto} "
          f"({sum(1 for p in dwin if p != (0, 0))} filled); weekly main {len(wmain)}, window {wfrom}; "
          f"monthly main {len(mmain)}{' +pad' if a.pad_months else ''}, window {mfrom}; "
          f"updated {series[-1][0]}, high {hi_p[1]/10000} on {hi_day}, low {lo_p[0]/10000} on {lo_day}")


if __name__ == '__main__':
    main()
