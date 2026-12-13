// IDS Charts: the page. Talks to the API served by IDS Price Service (same origin, 127.0.0.1).
import { buildChart } from './chart.js';
import { analysisShapes, drawingShapes } from './shapes.js';
import { addBars, suggestScale } from './gann.js';
import { alignCloses, compareLine, relativeStrength } from './compare.js';
import { atr, volatilityStop, vwap } from './indicators.js';
import { positionSize } from './risk.js';
import { LineSeries, LineStyle } from './vendor/lightweight-charts.mjs';
import { GROUPS, filterRows, sortRows, renderOverview } from './overview.js';
import { breadth, breadthLine, withRank } from './breadth.js';

const $ = (s) => document.querySelector(s);
const $$ = (s) => [...document.querySelectorAll(s)];
const UNITS = { day: 'day', week: 'week', month: 'month' };
const KEY = 'ids-charts';

const DEFAULTS = {
  symbol: null, period: 'day', style: 'candles', compare: { symbol: null, rs: false },
  tab: 'charts', overview: { group: null, sort: { key: 'name', dir: 'asc' } },
  ind: { sma: { on: false, n: 30 }, ema: { on: false, n: 20 }, bollinger: { on: false, n: 20, k: 2 }, volume: { on: true }, rsi: { on: false, n: 14 }, macd: { on: false }, atr: { on: false }, vstop: { on: false } },
  risk: 500,
};
/** Saved settings over the defaults, one indicator at a time, so a missing or broken setting falls back. */
function loadState() {
  let saved = {};
  try { saved = JSON.parse(localStorage.getItem(KEY) ?? '{}') ?? {}; } catch { saved = {}; }
  const ind = {};
  for (const [k, v] of Object.entries(DEFAULTS.ind)) ind[k] = { ...v, ...(typeof saved.ind?.[k] === 'object' ? saved.ind[k] : {}) };
  return {
    symbol: typeof saved.symbol === 'string' ? saved.symbol : null,
    period: ['day', 'week', 'month'].includes(saved.period) ? saved.period : 'day',
    style: ['candles', 'bars', 'hilo'].includes(saved.style) ? saved.style : 'candles',
    ind,
    compare: { symbol: typeof saved.compare?.symbol === 'string' ? saved.compare.symbol : null, rs: saved.compare?.rs === true },
    tab: saved.tab === 'overview' ? 'overview' : 'charts',
    risk: Number.isFinite(saved.risk) && saved.risk > 0 ? saved.risk : DEFAULTS.risk,
    overview: {
      group: GROUPS.includes(saved.overview?.group) ? saved.overview.group : null,
      sort: typeof saved.overview?.sort?.key === 'string' && ['asc', 'desc'].includes(saved.overview.sort.dir)
        ? { key: saved.overview.sort.key, dir: saved.overview.sort.dir } : { key: 'name', dir: 'asc' },
    },
  };
}
const state = loadState();
const save = () => localStorage.setItem(KEY, JSON.stringify(state));

let instruments = [], summary = null, bars = [], compareBars = [], view = null, drawings = [], analyses = [], tool = 'pointer', pending = null, liveTimer = null, today = null;
// Every load gets a number; an answer for an older load (the client clicked on meanwhile) is dropped, so one
// instrument's prices or drawings never end up under another's name.
let loadNo = 0;
// the instrument the chart, drawings and analyses on screen belong to (state.symbol changes first, on the click)
let shownSymbol = null;
const shown = new Set();

async function api(path, options) {
  const r = await fetch(path, options);
  if (r.status === 204) return null;
  if (!r.ok) throw new Error(`${path}: ${r.status}`);
  return r.json();
}

// ---- instruments ----

async function init() {
  instruments = await api('/api/instruments');
  renderList('');
  bindControls();
  const first = instruments.find((i) => i.symbol === state.symbol) ?? instruments.find((i) => i.kind === 'Index') ?? instruments[0];
  showTab(state.tab);
  if (first) await open(first.symbol);
}

// ---- Charts / Overview ----

function showTab(tab) {
  state.tab = tab; save();
  document.body.classList.toggle('overview', tab === 'overview');
  $('#overview').hidden = tab !== 'overview';
  $$('[data-tab]').forEach((b) => { b.classList.toggle('on', b.dataset.tab === tab); b.setAttribute('aria-selected', String(b.dataset.tab === tab)); });
  $('#search').placeholder = tab === 'overview' ? 'Filter by name or symbol' : 'Name or symbol';
  if (tab === 'overview') loadOverview();
}

async function loadOverview() {
  $('#overview-hint').textContent = summary ? '' : 'Loading…';
  try {
    summary = await api('/api/summary');
    renderOverviewTable();
  } catch (e) {
    $('#overview-hint').textContent = `The overview could not be loaded (${e.message}).`;
  }
}

function renderOverviewTable() {
  if (!summary) return;
  const o = state.overview;
  // rank within the rows shown, then sorted (so sorting by rank uses it)
  const rows = sortRows(withRank(filterRows(summary, o.group, $('#search').value)), o.sort.key, o.sort.dir);
  $('#overview-breadth').replaceChildren(...['FTSE 100', 'FTSE 250'].map((g) =>
    Object.assign(document.createElement('div'), { textContent: breadthLine(g, breadth(summary.filter((r) => r.group === g))) })));
  renderOverview($('#overview-table'), rows, o.sort, {
    onSort: (key) => {
      o.sort = o.sort.key === key ? { key, dir: o.sort.dir === 'asc' ? 'desc' : 'asc' }
        : { key, dir: ['name', 'group'].includes(key) ? 'asc' : 'desc' };   // numbers: biggest first
      save(); renderOverviewTable();
    },
    onOpen: (symbol) => { showTab('charts'); open(symbol); },
  });
  const days = [...new Set(summary.map((r) => r.date).filter(Boolean))].sort();
  $('#overview-hint').textContent = `${rows.length} of ${summary.length} instruments`
    + (days.length ? `, closes to ${days[days.length - 1]}` : '') + '. Click a heading to sort, a row to open its chart.';
}

function renderGroupButtons() {
  const bar = $('#overview-groups');
  bar.replaceChildren();
  for (const g of [null, ...GROUPS]) {
    const b = Object.assign(document.createElement('button'), { textContent: g ?? 'All' });
    b.dataset.group = g ?? '';
    b.classList.toggle('on', state.overview.group === g);
    b.addEventListener('click', () => { state.overview.group = g; save(); renderGroupButtons(); renderOverviewTable(); });
    bar.append(b);
  }
}

function renderList(filter) {
  const q = filter.trim().toLowerCase();
  const ul = $('#instruments');
  ul.replaceChildren();
  for (const title of GROUPS) {
    const items = instruments.filter((i) => (GROUPS.includes(i.group) ? i.group : 'Other') === title)
      .filter((i) => !q || i.name.toLowerCase().includes(q) || i.symbol.toLowerCase().includes(q));
    if (items.length === 0) continue;
    ul.append(Object.assign(document.createElement('li'), { className: 'head', textContent: title }));
    for (const i of items) {
      const li = document.createElement('li');
      li.className = 'item' + (i.symbol === state.symbol ? ' on' : '');
      li.dataset.symbol = i.symbol;
      li.innerHTML = `<span></span><span class="sym"></span>`;
      li.firstChild.textContent = i.name;
      li.lastChild.textContent = i.symbol;
      li.addEventListener('click', () => open(i.symbol));
      ul.append(li);
    }
  }
}

// ---- one instrument ----

async function open(symbol) {
  state.symbol = symbol;
  save();
  $$('#instruments li.item').forEach((li) => li.classList.toggle('on', li.dataset.symbol === symbol));
  const info = instruments.find((i) => i.symbol === symbol);
  $('#name').textContent = info?.name ?? symbol;
  $('#symbol').textContent = symbol;
  pending = null;
  const mine = ++loadNo;
  clearInterval(liveTimer);
  const answers = await Promise.all([
    api(`/api/bars/${encodeURIComponent(symbol)}?period=${state.period}`),
    api(`/api/drawings/${encodeURIComponent(symbol)}`),
    api(`/api/analyses/${encodeURIComponent(symbol)}`),
    fetchCompare(),
  ]);
  if (mine !== loadNo) return;
  [bars, drawings, analyses, compareBars] = answers;
  shownSymbol = symbol;
  today = null;
  shown.clear();
  $('#fan-scale').value = suggestScale(bars);
  renderAnalyses();
  render();
  startLive();
}

/** The bars again (another period, or another instrument to compare with); <keepRange>: the same dates stay in view. */
async function reloadBars(keepRange = false) {
  // still loading another instrument: load all of it, so its drawings and analyses are not left on these bars
  if (shownSymbol !== state.symbol) return open(state.symbol);
  const range = keepRange ? view?.chart.timeScale().getVisibleLogicalRange() : null;
  const mine = ++loadNo;
  clearInterval(liveTimer);
  const answers = await Promise.all([api(`/api/bars/${encodeURIComponent(state.symbol)}?period=${state.period}`), fetchCompare()]);
  if (mine !== loadNo) return;
  [bars, compareBars] = answers;
  today = null;
  $('#fan-scale').value = suggestScale(bars);
  render();
  if (range) view?.chart.timeScale().setVisibleLogicalRange(range);
  startLive();
}

function render() {
  view?.chart.remove();
  view = null;
  $('#empty').hidden = bars.length > 0;
  showLast();
  if (bars.length === 0) return;
  view = buildChart($('#chart'), bars, { style: state.style, indicators: state.ind, unit: UNITS[state.period] });
  view.chart.subscribeClick(onChartClick);
  view.chart.subscribeCrosshairMove(onCrosshair);
  view.chart.timeScale().setVisibleLogicalRange({ from: Math.max(0, bars.length - visibleBars()), to: bars.length + 10 });
  applyShapes();
  addCompare();
  if (today) drawToday();
}

const visibleBars = () => ({ day: 260, week: 260, month: 240 })[state.period];
const horizon = () => addBars(bars[bars.length - 1].date, 120, UNITS[state.period]);

function applyShapes() {
  if (!view) return;
  const ctx = { horizon: horizon(), bars };
  for (const name of [...view.overlay.groups.keys()]) view.overlay.set(name, null);
  drawings.forEach((d, i) => view.overlay.set(`mine:${i}`, drawingShapes(d, ctx)));
  for (const a of analyses) if (shown.has(a.window) && a.drawing) view.overlay.set(`ids:${a.window}`, analysisShapes(a.drawing, ctx));
}

function showLast(today) {
  // the store's latest day can lack a close (Yahoo sends it later): use the last day that has one
  const closed = bars.filter((b) => b.close !== null && b.close !== undefined);
  const last = today ?? closed[closed.length - 1];
  const prev = today ? today.previousClose : closed[closed.length - 2]?.close;
  const el = $('#last');
  if (!last) { el.textContent = ''; return; }
  const change = prev ? ((last.close - prev) / prev) * 100 : null;
  el.textContent = `${fmt(last.close)}${change === null ? '' : `  ${change >= 0 ? '+' : ''}${change.toFixed(2)}%`}${today ? '  (today, about 15 minutes behind)' : `  (${last.date})`}`;
  el.className = change === null ? '' : change >= 0 ? 'up' : 'down';
}

const fmt = (x) => (x === null || x === undefined ? '' : Number(x).toLocaleString('en-GB', { maximumFractionDigits: 2 }));

function onCrosshair(p) {
  const d = p.seriesData?.get(view?.main);
  $('#legend').textContent = d ? `${p.time}  O ${fmt(d.open)}  H ${fmt(d.high)}  L ${fmt(d.low)}  C ${fmt(d.close)}` : '';
}

// ---- compare with another instrument (IDS's Comparative and Relative charts) ----

/** The compared instrument's bars for the chosen period (none when not comparing, or comparing with itself). */
function fetchCompare() {
  const c = state.compare.symbol;
  if (!c || c === state.symbol) return Promise.resolve([]);
  return api(`/api/bars/${encodeURIComponent(c)}?period=${state.period}`).catch(() => []);
}

/** The compare line on the price pane, based at the first bar in view and redrawn as the chart scrolls, and the
 *  relative strength pane. */
function addCompare() {
  const c = state.compare.symbol;
  const aligned = c && c !== state.symbol ? alignCloses(bars, compareBars) : [];
  updateCompareControls(aligned);
  if (aligned.length === 0) return;
  const chart = view.chart;
  const cmp = chart.addSeries(LineSeries, { color: '#d4a017', lineWidth: 2, priceLineVisible: false, crosshairMarkerVisible: false, title: c }, 0);
  const dates = aligned.map((p) => p.date);
  let from = -1, queued = false;
  const rebase = () => {
    queued = false;
    if (view?.chart !== chart) return;   // the chart was drawn again meanwhile
    const range = chart.timeScale().getVisibleLogicalRange();
    const first = bars[Math.max(0, Math.min(bars.length - 1, Math.ceil(range?.from ?? 0)))].date;
    let i = dates.findIndex((d) => d >= first);
    if (i < 0) i = dates.length - 1;
    if (i === from) return;
    from = i;
    cmp.setData(compareLine(aligned, i));
  };
  rebase();
  chart.timeScale().subscribeVisibleLogicalRangeChange(() => { if (!queued) { queued = true; requestAnimationFrame(rebase); } });
  if (state.compare.rs) {
    const rs = chart.addSeries(LineSeries, { color: '#d4a017', lineWidth: 1, priceLineVisible: false, title: `÷ ${c}` }, chart.panes().length);
    rs.setData(relativeStrength(aligned));
    rs.createPriceLine({ price: 100, color: getComputedStyle(document.documentElement).getPropertyValue('--muted').trim(), lineStyle: LineStyle.Dotted, axisLabelVisible: false });
    chart.panes().forEach((p, i) => p.setStretchFactor(i === 0 ? 4 : 1));
  }
  view.compare = cmp;
}

function updateCompareControls(aligned) {
  const c = state.compare.symbol;
  $('#compare-clear').hidden = !c;
  const box = $('#compare');
  if (document.activeElement !== box) box.value = c ?? '';
  box.title = !c ? '' : c === state.symbol ? 'This is the instrument on the chart'
    : aligned.length === 0 && bars.length > 0 ? `No days in common with ${c}` : '';
}

function setCompare(symbol) {
  state.compare.symbol = symbol;
  save();
  reloadBars(true);
}

/** An instrument from what was typed: its symbol or its name, in any case. */
function findInstrument(text) {
  const q = text.trim().toLowerCase();
  return instruments.find((i) => i.symbol.toLowerCase() === q) ?? instruments.find((i) => i.name.toLowerCase() === q);
}

// ---- picture and print ----

/** The chart as a canvas, in light colours, with the instrument's name, period and date across the top. */
async function picture() {
  const range = view.chart.timeScale().getVisibleLogicalRange();
  const dark = matchMedia('(prefers-color-scheme: dark)').matches;
  const frame = () => new Promise((r) => requestAnimationFrame(r));
  if (dark) {   // draw it again in the light colours
    document.documentElement.classList.add('light');
    render();
    view.chart.timeScale().setVisibleLogicalRange(range);
    await frame(); await frame();
  }
  try {
    const shot = view.chart.takeScreenshot();
    const k = shot.width / $('#chart').clientWidth;
    const top = Math.round(44 * k);
    const out = Object.assign(document.createElement('canvas'), { width: shot.width, height: shot.height + top });
    const g = out.getContext('2d');
    g.fillStyle = '#ffffff'; g.fillRect(0, 0, out.width, out.height);
    g.fillStyle = '#1d2430';
    g.font = `600 ${Math.round(18 * k)}px "Segoe UI", system-ui, sans-serif`;
    const title = `${$('#name').textContent}  ${$('#symbol').textContent}`;
    g.fillText(title, 12 * k, 28 * k);
    const w = g.measureText(title).width;
    g.font = `${Math.round(13 * k)}px "Segoe UI", system-ui, sans-serif`;
    g.fillStyle = '#6b7480';
    const period = { day: 'Daily', week: 'Weekly', month: 'Monthly' }[state.period];
    const cmp = view.compare ? `, compared with ${state.compare.symbol}` : '';
    g.fillText(`${period}${cmp}. ${$('#last').textContent}`, 12 * k + w + 16 * k, 28 * k);
    g.drawImage(shot, 0, top);
    return out;
  } finally {
    if (dark) {
      document.documentElement.classList.remove('light');
      const r = view.chart.timeScale().getVisibleLogicalRange();
      render();
      view.chart.timeScale().setVisibleLogicalRange(r ?? range);
    }
  }
}

async function savePicture() {
  if (!view) return;
  const canvas = await picture();
  const a = document.createElement('a');
  const last = bars[bars.length - 1]?.date ?? '';
  a.download = `${$('#name').textContent} ${state.period} ${last}.png`.replace(/[\\/:*?"<>|^]/g, '');
  a.href = canvas.toDataURL('image/png');
  a.click();
}

async function printChart() {
  if (!view) return;
  const canvas = await picture();
  const img = $('#print-image');
  await new Promise((resolve) => { img.onload = resolve; img.src = canvas.toDataURL('image/png'); });
  // the print shows only this picture; printing from the browser's menu instead prints the page as it is
  document.body.classList.add('printing');
  window.print();
}

// ---- today's bar ----

function startLive() {
  clearInterval(liveTimer);
  if (state.period !== 'day' || bars.length === 0) return;
  const mine = loadNo, symbol = state.symbol;
  const poll = async () => {
    try {
      const t = await api(`/api/today/${encodeURIComponent(symbol)}`);
      if (mine !== loadNo || !t || !view || t.date <= bars[bars.length - 1].date) return;
      today = t;
      drawToday();
    } catch { /* the service may be busy: try again at the next poll */ }
  };
  poll();
  liveTimer = setInterval(poll, 60_000);
}

/** Today's bar on the chart, drawn the way the chosen style draws the others. */
function drawToday() {
  const t = today, open = t.open ?? t.close;
  view.main.update(state.style === 'hilo'
    ? { time: t.date, open: t.low, high: t.high, low: t.low, close: t.low }
    : { time: t.date, open, high: t.high, low: t.low, close: t.close });
  showLast(t);
}

// ---- saved IDS analyses ----

function renderAnalyses() {
  const ul = $('#analyses');
  ul.replaceChildren();
  $('#analyses-hint').hidden = analyses.length > 0;
  for (const a of analyses) {
    const li = document.createElement('li');
    const label = document.createElement('label');
    const box = Object.assign(document.createElement('input'), { type: 'checkbox', disabled: !a.drawing });
    box.addEventListener('change', () => { if (box.checked) shown.add(a.window); else shown.delete(a.window); applyShapes(); });
    label.append(box, ` ${a.description || a.title || 'Analysis ' + a.window}`);
    const small = document.createElement('small');
    const skipped = a.drawing ? a.drawing.anchors.flatMap((x) => x.retraces).filter((r) => !(r.ratio >= 0 && r.ratio <= 1)).length : 0;
    small.textContent = [a.folder, a.saved && `saved ${a.saved}`, !a.drawing && 'cannot be shown',
      skipped > 0 && `partly shown: ${skipped} retracement${skipped > 1 ? 's' : ''} of a kind not yet understood`].filter(Boolean).join(' · ');
    li.append(label, small);
    ul.append(li);
  }
}

// ---- tools ----

const HINTS = {
  pointer: '',
  fan: 'Click a high or a low: the fan runs up from a low and down from a high.',
  retrace: 'Click the start of the move, then its end.',
  cycles: 'Click the bar the cycles count from.',
  hline: 'Click a price.',
  delete: 'Click one of your drawings to delete it (saved IDS analyses are not changed).',
  vwap: 'Click the bar to start from, such as a high or a low: the volume-weighted average price from there to today.',
  size: 'Click the price of your stop.',
};

/** The last bar with a close (Yahoo can send today's bar before its close). */
const lastClosed = () => [...bars].reverse().find((b) => b.close !== null && b.close !== undefined);

/** Position size for a stop at <stop> (by default the volatility stop), shown in the hint line. */
function showSize(stop) {
  const last = lastClosed();
  if (!last) return;
  const a = atr(bars, 14);
  const vs = volatilityStop(bars, 22, 3);
  const s = stop ?? vs[vs.length - 1];
  if (s === null || s === undefined) { $('#tool-hint').textContent = 'Not enough bars for the volatility stop: click your stop price.'; return; }
  const info = instruments.find((i) => i.symbol === shownSymbol);
  const r = positionSize({ risk: state.risk, close: last.close, stop: s, currency: info?.currency, atr: a[a.length - 1], period: state.period });
  $('#tool-hint').textContent = r.error ?? `${stop === undefined ? 'With the volatility stop: ' : ''}${r.label}`;
}

function setTool(t) {
  tool = t;
  pending = null;
  $$('#toolbar button[data-tool]').forEach((b) => b.classList.toggle('on', b.dataset.tool === t));
  $('#chart').classList.toggle('drawing', t !== 'pointer');
  $('#tool-hint').textContent = HINTS[t];
  if (t === 'size') showSize();
}

function onChartClick(p) {
  if (tool === 'pointer' || !p.point || !view || shownSymbol !== state.symbol) return;   // still loading another instrument
  if (tool === 'delete') {
    const hit = view.overlay.hit(p.point.x, p.point.y, $('#chart').clientWidth, (g) => g.startsWith('mine:'));
    if (!hit) return;
    drawings.splice(Number(hit.group.slice(5)), 1);
    return saveDrawings();
  }
  const i = Math.max(0, Math.min(bars.length - 1, Math.round(p.logical ?? bars.length - 1)));
  const bar = bars[i];
  let price = view.main.coordinateToPrice(p.point.y);
  if (price === null) return;
  // a click near the bar's high or low takes that price exactly
  const yHigh = view.main.priceToCoordinate(bar.high), yLow = view.main.priceToCoordinate(bar.low);
  if (Math.abs(p.point.y - yHigh) < 10) price = bar.high;
  else if (Math.abs(p.point.y - yLow) < 10) price = bar.low;
  const unit = UNITS[state.period];
  if (tool === 'fan') {
    const dir = Math.abs(price - bar.low) <= Math.abs(price - bar.high) ? 1 : -1;
    const scale = Number($('#fan-scale').value) || suggestScale(bars);
    drawings.push({ type: 'fan', date: bar.date, price: dir > 0 ? bar.low : bar.high, dir, scale, unit });
  } else if (tool === 'retrace') {
    if (!pending) { pending = { date: bar.date, price }; $('#tool-hint').textContent = 'Now click the end of the move.'; return; }
    drawings.push({ type: 'retrace', d1: pending.date, p1: pending.price, d2: bar.date, p2: price });
    pending = null;
    $('#tool-hint').textContent = HINTS.retrace;
  } else if (tool === 'cycles') {
    drawings.push({ type: 'cycles', date: bar.date, every: Number($('#cycle-every').value) || 30, count: 8, unit });
  } else if (tool === 'size') {
    return showSize(price);
  } else if (tool === 'vwap') {
    if (vwap(bars, bar.date).points.length === 0) {
      $('#tool-hint').textContent = 'No volume from this day on, so no VWAP (IDS history before 2003 has none).';
      return;
    }
    drawings.push({ type: 'vwap', date: bar.date });
  } else if (tool === 'hline') {
    drawings.push({ type: 'hline', price: Math.round(price * 100) / 100 });
  }
  saveDrawings();
}

async function saveDrawings() {
  applyShapes();
  try {
    await fetch(`/api/drawings/${encodeURIComponent(shownSymbol)}`, {
      method: 'PUT', headers: { 'Content-Type': 'application/json' }, body: JSON.stringify(drawings),
    }).then((r) => { if (!r.ok) throw new Error(r.status); });
  } catch (e) {
    $('#tool-hint').textContent = `Your drawings could not be saved (${e.message}).`;
  }
}

// ---- controls ----

function bindControls() {
  $('#search').addEventListener('input', (e) => { renderList(e.target.value); renderOverviewTable(); });
  $('#search').addEventListener('keydown', (e) => {
    if (e.key !== 'Enter') return;
    const first = state.tab === 'overview' ? $('#overview-table tbody tr') : $('#instruments li.item');
    if (!first) return;
    if (state.tab === 'overview') showTab('charts');
    open(first.dataset.symbol);
  });
  $$('[data-tab]').forEach((b) => b.addEventListener('click', () => showTab(b.dataset.tab)));
  renderGroupButtons();
  $('#picture').addEventListener('click', () => savePicture().catch((e) => { $('#tool-hint').textContent = `The picture could not be made (${e.message}).`; }));
  window.addEventListener('afterprint', () => document.body.classList.remove('printing'));
  $('#print').addEventListener('click', () => printChart().catch((e) => { $('#tool-hint').textContent = `The chart could not be printed (${e.message}).`; }));
  $$('[data-period]').forEach((b) => {
    b.classList.toggle('on', b.dataset.period === state.period);
    b.addEventListener('click', () => {
      state.period = b.dataset.period; save();
      $$('[data-period]').forEach((x) => x.classList.toggle('on', x === b));
      reloadBars();
    });
  });
  $$('[data-style]').forEach((b) => {
    b.classList.toggle('on', b.dataset.style === state.style);
    b.addEventListener('click', () => {
      state.style = b.dataset.style; save();
      $$('[data-style]').forEach((x) => x.classList.toggle('on', x === b));
      render();
    });
  });
  $$('[data-ind]').forEach((box) => {
    box.checked = !!state.ind[box.dataset.ind]?.on;
    box.addEventListener('change', () => { state.ind[box.dataset.ind].on = box.checked; save(); render(); });
  });
  $$('[data-param]').forEach((input) => {
    const p = input.dataset.param;
    const [ind, field] = p === 'bollingerK' ? ['bollinger', 'k'] : [p, 'n'];
    input.value = state.ind[ind][field];
    input.addEventListener('change', () => { state.ind[ind][field] = Number(input.value); save(); render(); });
  });
  $('#compare-list').replaceChildren(...instruments.map((i) => Object.assign(document.createElement('option'), { value: i.symbol, label: i.name })));
  const pick = () => {
    const box = $('#compare');
    if (box.value.trim() === '') { if (state.compare.symbol) setCompare(null); return; }
    const i = findInstrument(box.value);
    if (i && i.symbol !== state.compare.symbol) setCompare(i.symbol);
  };
  $('#compare').addEventListener('change', pick);
  $('#compare').addEventListener('keydown', (e) => { if (e.key === 'Enter') pick(); });
  $('#compare-clear').addEventListener('click', () => { $('#compare').value = ''; setCompare(null); });
  $('#compare-rs').checked = state.compare.rs;
  $('#compare-rs').addEventListener('change', (e) => { state.compare.rs = e.target.checked; save(); setCompare(state.compare.symbol); });
  $$('#toolbar button[data-tool]').forEach((b) => b.addEventListener('click', () => setTool(b.dataset.tool)));
  $('#risk').value = state.risk;
  $('#risk').addEventListener('change', (e) => {
    const v = Number(e.target.value);
    if (v > 0) { state.risk = v; save(); } else e.target.value = state.risk;
    if (tool === 'size') showSize();
  });
  document.addEventListener('keydown', (e) => { if (e.key === 'Escape') setTool('pointer'); });
}

init().catch((e) => {
  const p = Object.assign(document.createElement('p'), { textContent: `IDS Charts could not start: ${e.message}` });
  p.style.cssText = 'color:#c0392b;padding:12px';
  document.body.append(p);
});

// For the end-to-end test (tests/web/smoke.mjs): read-only access to the current chart.
window.idsCharts = { get view() { return view; }, get drawings() { return drawings; }, setVisibleRange: (from, to) => view?.chart.timeScale().setVisibleRange({ from, to }) };
