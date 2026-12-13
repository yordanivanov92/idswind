// Builds the chart for one instrument and period: price series, volume, indicators and the shapes overlay.
import { createChart, CandlestickSeries, BarSeries, HistogramSeries, LineSeries, CrosshairMode, LineStyle, LineType } from './vendor/lightweight-charts.mjs';
import { sma, ema, bollinger, rsi, macd, atr, volatilityStop } from './indicators.js';
import { ShapesOverlay } from './overlay.js';

const css = (name) => getComputedStyle(document.documentElement).getPropertyValue(name).trim();

export function buildChart(el, bars, { style, indicators, unit }) {
  const chart = createChart(el, {
    autoSize: true,
    layout: { background: { color: css('--bg') }, textColor: css('--fg'), attributionLogo: true },
    grid: { vertLines: { color: css('--line') }, horzLines: { color: css('--line') } },
    crosshair: { mode: CrosshairMode.Normal },
    rightPriceScale: { borderColor: css('--line') },
    timeScale: { borderColor: css('--line'), rightOffset: 12 },
  });
  const up = css('--up'), down = css('--down');
  const data = bars.map((b) => ({ time: b.date, open: b.open ?? b.close ?? b.low, high: b.high, low: b.low, close: b.close ?? b.open ?? b.high }));
  let main;
  if (style === 'candles') {
    main = chart.addSeries(CandlestickSeries, { upColor: up, downColor: down, borderVisible: false, wickUpColor: up, wickDownColor: down });
    main.setData(data);
  } else {
    main = chart.addSeries(BarSeries, { upColor: up, downColor: down, openVisible: style === 'bars', thinBars: true });
    // high–low bars, as IDS draws them: the close tick is put on the low, where it disappears into the bar
    main.setData(style === 'bars' ? data : data.map((d) => ({ ...d, open: d.low, close: d.low, color: css('--fg') })));
  }
  const closes = data.map((d) => d.close);
  const line = (values, color, opts = {}, pane = 0) => {
    const s = chart.addSeries(LineSeries, { color, lineWidth: 1, priceLineVisible: false, lastValueVisible: false, crosshairMarkerVisible: false, ...opts }, pane);
    s.setData(values.map((v, i) => (v === null ? { time: data[i].time } : { time: data[i].time, value: v })));
    return s;
  };

  if (indicators.sma?.on) line(sma(closes, indicators.sma.n), '#e07b00');
  if (indicators.ema?.on) line(ema(closes, indicators.ema.n), '#8e44ad');
  if (indicators.bollinger?.on) {
    const b = bollinger(closes, indicators.bollinger.n, indicators.bollinger.k);
    line(b.middle, '#2f6fdd'); line(b.upper, '#2f6fdd', { lineStyle: LineStyle.Dashed }); line(b.lower, '#2f6fdd', { lineStyle: LineStyle.Dashed });
  }
  if (indicators.vstop?.on) {
    // under the price: the highest high of 22 bars − 3 × ATR(22), drawn in steps
    line(volatilityStop(bars, 22, 3), '#c0392b', { lineStyle: LineStyle.Dotted, lineType: LineType.WithSteps, lineWidth: 2 });
  }
  if (indicators.volume?.on && bars.some((b) => b.volume)) {
    const v = chart.addSeries(HistogramSeries, { priceScaleId: 'vol', priceFormat: { type: 'volume' }, lastValueVisible: false, priceLineVisible: false });
    v.setData(bars.map((b, i) => ({ time: b.date, value: b.volume ?? 0, color: data[i].close >= data[i].open ? up + '66' : down + '66' })));
    chart.priceScale('vol').applyOptions({ scaleMargins: { top: 0.82, bottom: 0 } });
  }
  let pane = 1;
  if (indicators.rsi?.on) {
    const r = line(rsi(closes, indicators.rsi.n), '#8e44ad', { lastValueVisible: true }, pane);
    r.createPriceLine({ price: 70, color: css('--muted'), lineStyle: LineStyle.Dotted, axisLabelVisible: false });
    r.createPriceLine({ price: 30, color: css('--muted'), lineStyle: LineStyle.Dotted, axisLabelVisible: false });
    pane++;
  }
  if (indicators.macd?.on) {
    const m = macd(closes);
    const h = chart.addSeries(HistogramSeries, { priceLineVisible: false, lastValueVisible: false }, pane);
    h.setData(m.histogram.map((v, i) => (v === null ? { time: data[i].time } : { time: data[i].time, value: v, color: v >= 0 ? up : down })));
    line(m.line, '#2f6fdd', {}, pane); line(m.signal, '#e07b00', {}, pane);
    pane++;
  }
  if (indicators.atr?.on) {
    line(atr(bars, 14), '#0f8b8d', { lastValueVisible: true }, pane);
    pane++;
  }
  // the price pane gets four parts of the height, each indicator pane one (setHeight on one pane takes the space
  // from its neighbour, so proportions are set instead)
  chart.panes().forEach((p, i) => p.setStretchFactor(i === 0 ? 4 : 1));

  const overlay = new ShapesOverlay();
  main.attachPrimitive(overlay);
  overlay.setAxis(bars.map((b) => b.date), unit);
  return { chart, main, overlay, data };
}
