// The market overview (IDS's General Summaries): one row per instrument from /api/summary.

/** The groups, in the order the instrument list and the overview show them. */
export const GROUPS = ['Indices', 'FTSE 100', 'FTSE 250', 'ETFs', 'Other'];

/** Rows in <group> (null: all) whose name or symbol contains <text>, in any case. */
export function filterRows(rows, group, text) {
  const q = (text ?? '').trim().toLowerCase();
  return rows.filter((r) => (!group || r.group === group)
    && (!q || r.name.toLowerCase().includes(q) || r.symbol.toLowerCase().includes(q)));
}

/** A sorted copy. Numbers with no value go last whichever way round; names ignore case; groups follow GROUPS. */
export function sortRows(rows, key, dir) {
  const sign = dir === 'desc' ? -1 : 1;
  const value = (r) => (key === 'group' ? GROUPS.indexOf(r.group) : r[key]);
  return [...rows].sort((x, y) => {
    const a = value(x), b = value(y);
    const noA = a === null || a === undefined, noB = b === null || b === undefined;
    if (noA || noB) return noA === noB ? 0 : noA ? 1 : -1;
    if (typeof a === 'string') return sign * a.localeCompare(b, 'en-GB', { sensitivity: 'base' });
    return sign * (a - b);
  });
}

export const changeClass = (x) => (x === null || x === undefined || x === 0 ? '' : x > 0 ? 'up' : 'down');

const num = (x, digits = 2) => (x === null || x === undefined ? '' : Number(x).toLocaleString('en-GB', { maximumFractionDigits: digits }));
const pct = (x) => (x === null || x === undefined ? '' : `${x > 0 ? '+' : ''}${x.toFixed(2)}%`);

/** The table's columns: key, heading, how a value is shown, whether it is coloured by sign, and a tooltip. */
export const COLUMNS = [
  { key: 'name', head: 'Name' },
  { key: 'group', head: 'Group' },
  { key: 'date', head: 'Date', title: 'The last day with a close' },
  { key: 'close', head: 'Close', show: num },
  { key: 'day', head: 'Day', show: pct, colour: true },
  { key: 'week', head: 'Week', show: pct, colour: true, title: 'Change over 5 trading days' },
  { key: 'month', head: 'Month', show: pct, colour: true, title: 'Change over 21 trading days' },
  { key: 'ytd', head: 'Year to date', show: pct, colour: true, title: 'Since the last close of last year' },
  { key: 'year', head: '1 year', show: pct, colour: true, title: 'Change over 252 trading days' },
  { key: 'momentum', head: 'Momentum', show: pct, colour: true,
    title: 'Change over the last year, leaving out the last month (close 21 days ago against 252 days ago)' },
  { key: 'rank', head: 'Rank', show: (x) => num(x, 0), title: 'Momentum ranked among the instruments shown: 100 is the strongest' },
  { key: 'high52', head: '52-wk high', show: num },
  { key: 'low52', head: '52-wk low', show: num },
  { key: 'fromHigh', head: 'From high', show: pct, title: 'How far below the 52-week high' },
  { key: 'rsi', head: 'RSI', show: (x) => num(x, 0), title: 'RSI(14): 70 and over is often read as overbought, 30 and under as oversold' },
  { key: 'vsSma50', head: 'vs 50-day', show: pct, colour: true, title: 'Close against its 50-day average' },
  { key: 'vsSma200', head: 'vs 200-day', show: pct, colour: true, title: 'Close against its 200-day average' },
  { key: 'volumeRatio', head: 'Volume', show: (x) => (x === null || x === undefined ? '' : `${x.toFixed(2)}×`), title: 'Last volume against its 20-day average' },
];

/** Fills <table> with <rows>. <sort> is {key, dir}; onSort(key) and onOpen(symbol) are called on clicks. */
export function renderOverview(table, rows, sort, { onSort, onOpen }) {
  const latest = rows.reduce((m, r) => (r.date && r.date > m ? r.date : m), '');
  const head = document.createElement('tr');
  for (const c of COLUMNS) {
    const th = document.createElement('th');
    th.textContent = c.head;
    th.dataset.key = c.key;
    if (c.title) th.title = c.title;
    if (c.show) th.className = 'n';
    if (sort.key === c.key) { th.classList.add('sorted'); th.setAttribute('aria-sort', sort.dir === 'asc' ? 'ascending' : 'descending'); }
    th.addEventListener('click', () => onSort(c.key));
    head.append(th);
  }
  const body = document.createElement('tbody');
  for (const r of rows) {
    const tr = document.createElement('tr');
    tr.dataset.symbol = r.symbol;
    tr.title = `Open the chart of ${r.name}`;
    for (const c of COLUMNS) {
      const td = document.createElement('td');
      if (c.key === 'name') {
        td.append(r.name);
        const s = Object.assign(document.createElement('span'), { className: 'sym', textContent: r.symbol });
        td.append(' ', s);
      } else {
        td.textContent = c.show ? c.show(r[c.key]) : r[c.key] ?? '';
        if (c.show) td.className = 'n';
        if (c.colour) { const k = changeClass(r[c.key]); if (k) td.classList.add(k); }
        if (c.key === 'date' && r.date && r.date < latest) { td.classList.add('stale'); td.title = 'No newer close yet'; }
        if (c.key === 'rsi' && r.rsi !== null && (r.rsi >= 70 || r.rsi <= 30)) td.classList.add('strong');
      }
      tr.append(td);
    }
    tr.addEventListener('click', () => onOpen(r.symbol));
    body.append(tr);
  }
  const thead = document.createElement('thead');
  thead.append(head);
  table.replaceChildren(thead, body);
}
