// IDS Charts: the page. Talks to the API served by IDS Price Service (same origin, 127.0.0.1).
import { buildChart } from './chart.js';
import { analysisShapes, drawingShapes } from './shapes.js';
import { addBars, suggestScale } from './gann.js';

const $ = (s) => document.querySelector(s);
const $$ = (s) => [...document.querySelectorAll(s)];
const UNITS = { day: 'day', week: 'week', month: 'month' };
const KEY = 'ids-charts';

const DEFAULTS = {
  symbol: null, period: 'day', style: 'candles',
  ind: { sma: { on: false, n: 30 }, ema: { on: false, n: 20 }, bollinger: { on: false, n: 20, k: 2 }, volume: { on: true }, rsi: { on: false, n: 14 }, macd: { on: false } },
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
  };
}
const state = loadState();
const save = () => localStorage.setItem(KEY, JSON.stringify(state));

let instruments = [], bars = [], view = null, drawings = [], analyses = [], tool = 'pointer', pending = null, liveTimer = null, today = null;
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
  if (first) await open(first.symbol);
}

function renderList(filter) {
  const q = filter.trim().toLowerCase();
  const groups = [['Index', 'Indices'], ['Stock', 'Shares'], ['ETF', 'ETFs']];
  const ul = $('#instruments');
  ul.replaceChildren();
  for (const [kind, title] of [...groups, [null, 'Other']]) {
    const items = instruments.filter((i) => (kind ? i.kind === kind : !groups.some(([k]) => k === i.kind)))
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
  ]);
  if (mine !== loadNo) return;
  [bars, drawings, analyses] = answers;
  shownSymbol = symbol;
  today = null;
  shown.clear();
  $('#fan-scale').value = suggestScale(bars);
  renderAnalyses();
  render();
  startLive();
}

async function reloadBars() {
  const mine = ++loadNo;
  clearInterval(liveTimer);
  const answer = await api(`/api/bars/${encodeURIComponent(state.symbol)}?period=${state.period}`);
  if (mine !== loadNo) return;
  bars = answer;
  today = null;
  $('#fan-scale').value = suggestScale(bars);
  render();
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
  if (today) drawToday();
}

const visibleBars = () => ({ day: 260, week: 260, month: 240 })[state.period];
const horizon = () => addBars(bars[bars.length - 1].date, 120, UNITS[state.period]);

function applyShapes() {
  if (!view) return;
  const ctx = { horizon: horizon() };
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
};

function setTool(t) {
  tool = t;
  pending = null;
  $$('#toolbar button[data-tool]').forEach((b) => b.classList.toggle('on', b.dataset.tool === t));
  $('#chart').classList.toggle('drawing', t !== 'pointer');
  $('#tool-hint').textContent = HINTS[t];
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
  $('#search').addEventListener('input', (e) => renderList(e.target.value));
  $('#search').addEventListener('keydown', (e) => {
    if (e.key !== 'Enter') return;
    const first = $('#instruments li.item');
    if (first) open(first.dataset.symbol);
  });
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
  $$('#toolbar button[data-tool]').forEach((b) => b.addEventListener('click', () => setTool(b.dataset.tool)));
  document.addEventListener('keydown', (e) => { if (e.key === 'Escape') setTool('pointer'); });
}

init().catch((e) => {
  const p = Object.assign(document.createElement('p'), { textContent: `IDS Charts could not start: ${e.message}` });
  p.style.cssText = 'color:#c0392b;padding:12px';
  document.body.append(p);
});

// For the end-to-end test (tests/web/smoke.mjs): read-only access to the current chart.
window.idsCharts = { get view() { return view; }, get drawings() { return drawings; }, setVisibleRange: (from, to) => view?.chart.timeScale().setVisibleRange({ from, to }) };
