// End-to-end check of IDS Charts in a real browser (Playwright, pre-installed).
// Usage: node tests/web/smoke.mjs <url> <out folder> [search text]
//   e.g. after `IdsTool web --store <copy of prices.db> --ids <IDS folder>`:
//        node tests/web/smoke.mjs http://127.0.0.1:18732 /tmp/shots Prud
// Checks: the page starts without errors; search opens an instrument; Week and the RSI/MACD panes render;
// a Gann fan drawn on a low and a retracement are saved and come back after a reload; comparing with another
// instrument draws its line from the main price at the first bar in view, and relative strength adds a pane;
// the overview sorts and a row opens its chart; Save picture downloads a PNG and Print puts it in the page;
// the market health strip and Rank, an ATR pane, a VWAP saved with the drawings, and a position size. Screenshots for review.
import { createRequire } from 'node:module';
import { execSync } from 'node:child_process';
const require = createRequire(import.meta.url);
const { chromium } = require(require.resolve('playwright', { paths: [execSync('npm root -g').toString().trim()] }));

const [url, out = '.', search = 'FTSE 100'] = process.argv.slice(2);
if (!url) { console.error('usage: node tests/web/smoke.mjs <url of IdsTool web> [out folder] [search text]'); process.exit(2); }
const fail = (m) => { console.error('FAIL: ' + m); process.exit(1); };

const browser = await chromium.launch();
const page = await browser.newPage({ viewport: { width: 1440, height: 900 } });
const errors = [];
page.on('pageerror', (e) => errors.push(e.message));
page.on('console', (m) => { if (m.type() === 'error') errors.push(m.text()); });
await page.goto(url);
await page.evaluate(() => localStorage.clear());
await page.reload();
await page.waitForSelector('#instruments li.item');

await page.fill('#search', search);
await page.click('#instruments li.item');
await page.waitForFunction(() => window.idsCharts.view !== null);
const name = await page.textContent('#name');
console.log('opened', name);

// start clean for this instrument; whatever drawings it had are put back at the end
const symbol = await page.textContent('#symbol');
const before = await page.evaluate(async (s) => (await fetch(`/api/drawings/${encodeURIComponent(s)}`)).text(), symbol);
const putDrawings = (json) => page.evaluate(async ({ s, json }) =>
  fetch(`/api/drawings/${encodeURIComponent(s)}`, { method: 'PUT', headers: { 'Content-Type': 'application/json' }, body: json }), { s: symbol, json });
await putDrawings('[]');
await page.reload();
await page.waitForFunction(() => window.idsCharts.view !== null);

await page.click('[data-period=week]');
await page.click('#indicators summary');
await page.check('[data-ind=rsi]');
await page.check('[data-ind=macd]');
await page.click('#indicators summary');
await page.waitForTimeout(800);
await page.screenshot({ path: `${out}/smoke-1-week-rsi-macd.png` });
const panes = await page.evaluate(() => window.idsCharts.view.chart.panes().length);
if (panes !== 3) fail(`expected 3 panes (price, RSI, MACD), got ${panes}`);

/** Page coordinates of bar i's low (or high). */
const barPoint = (i, side) => page.evaluate(({ i, side }) => {
  const v = window.idsCharts.view, r = document.querySelector('#chart').getBoundingClientRect();
  const bar = v.data[i];
  return { x: r.left + v.chart.timeScale().logicalToCoordinate(i), y: r.top + v.main.priceToCoordinate(side === 'low' ? bar.low : bar.high) };
}, { i, side });

// the lowest low among the last 40 weekly bars
const low = await page.evaluate(() => {
  const d = window.idsCharts.view.data;
  let best = d.length - 40;
  for (let i = d.length - 40; i < d.length; i++) if (d[i].low < d[best].low) best = i;
  return best;
});
await page.click('[data-tool=fan]');
const p = await barPoint(low, 'low');
await page.mouse.click(p.x, p.y);
await page.waitForTimeout(700);   // the chart takes two clicks within about half a second as a double-click
await page.click('[data-tool=retrace]');
const n = await page.evaluate(() => window.idsCharts.view.data.length);
const a = await barPoint(low - 10, 'high'), b = await barPoint(low, 'low');   // a fall into the low: two different bars
await page.mouse.click(a.x, a.y);
await page.waitForTimeout(700);
await page.mouse.click(b.x, b.y);
await page.waitForTimeout(500);
await page.screenshot({ path: `${out}/smoke-2-fan-retrace.png` });

await page.reload();
await page.waitForFunction(() => window.idsCharts.view !== null);
await page.waitForTimeout(500);
const drawings = await page.evaluate(() => window.idsCharts.drawings.map((d) => d.type));
if (JSON.stringify(drawings) !== JSON.stringify(['fan', 'retrace'])) fail(`drawings after reload: ${JSON.stringify(drawings)}`);
const fan = await page.evaluate(() => window.idsCharts.drawings[0]);
if (fan.dir !== 1) fail('a fan drawn on a low should run upwards');
await page.screenshot({ path: `${out}/smoke-3-after-reload.png` });

// compare with the first index in the list, then relative strength in its own pane
const cmp = await page.$$eval('#compare-list option', (o, s) => o.map((x) => x.value).find((v) => v !== s), symbol);
await page.fill('#compare', cmp);
await page.press('#compare', 'Enter');
await page.waitForFunction(() => window.idsCharts.view?.compare);
const panesBefore = await page.evaluate(() => window.idsCharts.view.chart.panes().length);
await page.check('#compare-rs');
await page.waitForFunction((n) => window.idsCharts.view?.chart.panes().length === n + 1, panesBefore);
await page.waitForTimeout(500);
await page.screenshot({ path: `${out}/smoke-4-compare.png` });
// based at the first bar in view: there the compare line starts at the main price
const based = await page.evaluate(() => {
  const v = window.idsCharts.view, d = v.compare.data();
  const range = v.chart.timeScale().getVisibleLogicalRange();
  const first = v.data[Math.ceil(range.from)].time;
  const p = d.find((x) => x.time >= first), bar = v.data.find((x) => x.time === p.time);
  return { line: p.value, close: bar.close };
});
if (Math.abs(based.line - based.close) > 1e-6 * based.close) fail(`compare line not based at the first bar in view: ${JSON.stringify(based)}`);
await page.click('#compare-clear');
await page.uncheck('#compare-rs');
await page.waitForFunction(() => window.idsCharts.view && !window.idsCharts.view.compare);

// the overview: sort by 1-year change, biggest first, and a row click opens that chart
await page.click('[data-tab=overview]');
await page.waitForSelector('#overview-table tbody tr');
await page.click('#overview-table th[data-key=year]');
const years = await page.$$eval('#overview-table tbody tr', (rows) => rows.map((r) => r.children[8].textContent));
const nums = years.filter((y) => y !== '').map((y) => parseFloat(y));
if (nums.some((y, i) => i > 0 && y > nums[i - 1])) fail(`overview not sorted by 1 year, biggest first: ${years}`);
if (years.indexOf('') !== -1 && years.slice(years.indexOf('')).some((y) => y !== '')) fail('instruments without a 1-year change should come last');
await page.screenshot({ path: `${out}/smoke-5-overview.png` });
const rowSymbol = await page.getAttribute('#overview-table tbody tr:nth-child(2)', 'data-symbol');
await page.click('#overview-table tbody tr:nth-child(2)');
await page.waitForFunction((s) => document.querySelector('#symbol').textContent === s && window.idsCharts.view, rowSymbol);
if (!(await page.isVisible('#chart'))) fail('a row click should show the chart');

// milestone 3 in the overview: the market health strip, and Rank sorted strongest first
await page.click('[data-tab=overview]');
await page.waitForSelector('#overview-table tbody tr');
const strip = await page.$$eval('#overview-breadth div', (d) => d.map((x) => x.textContent));
if (strip.length !== 2 || !strip[0].startsWith('FTSE 100:') || !strip[1].startsWith('FTSE 250:')) fail(`market health strip: ${strip}`);
await page.click('#overview-table th[data-key=rank]');
const firstRank = await page.$eval('#overview-table tbody tr td:nth-child(11)', (td) => td.textContent);
if (firstRank !== '100') fail(`sorted by rank, the first row should be 100, got ${firstRank}`);
await page.screenshot({ path: `${out}/smoke-9-health.png` });
await page.click('[data-tab=charts]');
await page.waitForFunction(() => window.idsCharts.view);

// on the chart: an ATR pane, a VWAP that comes back after a reload, and a position size for a clicked stop
const shown = await page.textContent('#symbol');
const shownBefore = await page.evaluate(async (s) => (await fetch(`/api/drawings/${encodeURIComponent(s)}`)).text(), shown);
const panesNow = await page.evaluate(() => window.idsCharts.view.chart.panes().length);
await page.click('#indicators summary');
await page.check('[data-ind=atr]');
await page.check('[data-ind=vstop]');
await page.click('#indicators summary');
await page.waitForFunction((n) => window.idsCharts.view?.chart.panes().length === n + 1, panesNow);
await page.click('[data-tool=vwap]');
const bars = await page.evaluate(() => window.idsCharts.view.data.length);
const v = await barPoint(bars - 30, 'low');
await page.mouse.click(v.x, v.y);
await page.waitForTimeout(700);
await page.reload();
await page.waitForFunction(() => window.idsCharts.view !== null);
await page.waitForTimeout(500);
const types = await page.evaluate(() => window.idsCharts.drawings.map((d) => d.type));
if (!types.includes('vwap')) fail(`a VWAP should be saved with the drawings, got ${JSON.stringify(types)}`);
await page.click('[data-tool=size]');
const lowest = await page.evaluate(() => {
  const d = window.idsCharts.view.data;
  let best = d.length - 40;
  for (let i = d.length - 40; i < d.length; i++) if (d[i].low < d[best].low) best = i;
  return best;
});
const stopAt = await barPoint(lowest, 'low');
await page.mouse.click(stopAt.x, stopAt.y);
await page.waitForTimeout(500);
const hint = await page.textContent('#tool-hint');
if (!hint.startsWith('Buy ')) fail(`a stop click should give a position size, got "${hint}"`);
await page.screenshot({ path: `${out}/smoke-10-risk.png` });
await page.keyboard.press('Escape');
await page.evaluate(async ({ s, json }) => fetch(`/api/drawings/${encodeURIComponent(s)}`,
  { method: 'PUT', headers: { 'Content-Type': 'application/json' }, body: json }), { s: shown, json: shownBefore });

// save a picture (in dark colours on screen: the picture is black on white all the same), then print
await page.emulateMedia({ colorScheme: 'dark' });
await page.waitForTimeout(300);
const [download] = await Promise.all([page.waitForEvent('download'), page.click('#picture')]);
const file = `${out}/smoke-6-picture.png`;
await download.saveAs(file);
const { readFileSync } = await import('node:fs');
const png = readFileSync(file);
if (png.length < 10_000 || png.toString('latin1', 1, 4) !== 'PNG') fail(`the picture is not a PNG (${png.length} bytes)`);
await page.evaluate(() => { window.printed = 0; window.print = () => { window.printed++; }; });
await page.click('#print');
await page.waitForFunction(() => window.printed === 1);
if (!(await page.getAttribute('#print-image', 'src'))?.startsWith('data:image/png')) fail('print should put the picture in the page');
await page.emulateMedia({ media: 'print' });
await page.screenshot({ path: `${out}/smoke-7-print.png` });
if (await page.isVisible('#chart')) fail('the Print button should print only its picture');
// printing from the browser's menu: the chart as on screen, without the controls
await page.evaluate(() => window.dispatchEvent(new Event('afterprint')));
if (!(await page.isVisible('#chart')) || await page.isVisible('header') || await page.isVisible('#print-image'))
  fail('printing from the browser menu should show the chart and nothing else');
await page.screenshot({ path: `${out}/smoke-8-browser-print.png` });
await page.emulateMedia({ media: 'screen', colorScheme: 'light' });

await putDrawings(before);
if (errors.length) fail('page errors: ' + errors.join(' | '));
await browser.close();
console.log('PASS');
