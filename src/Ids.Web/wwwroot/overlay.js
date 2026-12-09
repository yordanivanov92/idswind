// Draws shapes (shapes.js) over a Lightweight Charts series: a series primitive, in CSS pixels.
import { logicalForDate } from './gann.js';

export class ShapesOverlay {
  constructor() { this.groups = new Map(); this.dates = []; this.unit = 'day'; }

  attached({ chart, series, requestUpdate }) { this.chart = chart; this.series = series; this.requestUpdate = requestUpdate; }
  detached() { this.chart = this.series = null; }

  /** Replaces one named group of shapes (e.g. 'mine', 'ids:149'); null removes it. */
  set(name, shapes) {
    if (shapes) this.groups.set(name, shapes); else this.groups.delete(name);
    this.requestUpdate?.();
  }

  setAxis(dates, unit) { this.dates = dates; this.unit = unit; this.requestUpdate?.(); }

  x(date) {
    if (date === null) return null;
    return this.chart.timeScale().logicalToCoordinate(logicalForDate(this.dates, date, this.unit));
  }
  y(price) { return this.series.priceToCoordinate(price); }

  /** Pixel geometry of every shape, for drawing and for hit-testing. */
  layout(width) {
    const out = [];
    for (const [group, shapes] of this.groups) {
      shapes.forEach((s, index) => {
        const base = { group, index, s };
        if (s.kind === 'seg') {
          const x1 = this.x(s.d1), y1 = this.y(s.p1), x2 = this.x(s.d2), y2 = this.y(s.p2);
          if ([x1, y1, x2, y2].some((v) => v === null)) return;
          out.push({ ...base, line: [x1, y1, x2, y2] });
        } else if (s.kind === 'h') {
          const y = this.y(s.p);
          if (y === null) return;
          const x1 = s.d1 ? this.x(s.d1) ?? 0 : 0, x2 = s.d2 ? this.x(s.d2) ?? width : width;
          out.push({ ...base, line: [x1, y, x2, y] });
        } else if (s.kind === 'v') {
          const x = this.x(s.d);
          if (x === null) return;
          out.push({ ...base, vertical: x });
        } else if (s.kind === 'dot' || s.kind === 'text') {
          const x = this.x(s.d), y = this.y(s.p);
          if (x === null || y === null) return;
          out.push({ ...base, point: [x, y] });
        }
      });
    }
    return out;
  }

  /** The group and index of the shape nearest to (px, py), within 8 pixels; only groups for which ok(group) holds. */
  hit(px, py, width, ok) {
    let best = null, bestD = 8;
    for (const g of this.layout(width)) {
      if (!ok(g.group)) continue;
      let d = Infinity;
      if (g.line) d = distanceToSegment(px, py, ...g.line);
      else if (g.vertical !== undefined) d = Math.abs(px - g.vertical);
      else if (g.point) d = Math.hypot(px - g.point[0], py - g.point[1]);
      if (d < bestD) { bestD = d; best = g; }
    }
    return best;
  }

  updateAllViews() {}

  paneViews() {
    return [{
      zOrder: () => 'top',
      renderer: () => ({
        draw: (target) => target.useMediaCoordinateSpace(({ context: c, mediaSize }) => {
          if (!this.chart) return;
          c.save();
          c.font = '11px "Segoe UI", system-ui, sans-serif';
          c.lineWidth = 1;
          for (const g of this.layout(mediaSize.width)) {
            const s = g.s;
            c.strokeStyle = c.fillStyle = s.color;
            c.setLineDash(s.dashed ? [5, 4] : []);
            if (g.line) {
              const [x1, y1, x2, y2] = g.line;
              c.beginPath(); c.moveTo(x1, y1); c.lineTo(x2, y2); c.stroke();
              if (s.label) { c.textAlign = 'right'; c.fillText(s.label, Math.min(x2, mediaSize.width) - 4, (s.kind === 'h' ? y2 : y2) - 4); }
            } else if (g.vertical !== undefined) {
              c.beginPath(); c.moveTo(g.vertical, 0); c.lineTo(g.vertical, mediaSize.height); c.stroke();
              if (s.label) { c.textAlign = 'left'; c.fillText(s.label, g.vertical + 3, mediaSize.height - 6); }
            } else if (s.kind === 'dot') {
              c.setLineDash([]); c.beginPath(); c.arc(g.point[0], g.point[1], 4, 0, Math.PI * 2); c.stroke();
            } else if (s.kind === 'text') {
              c.textAlign = 'left';
              s.lines.forEach((line, i) => c.fillText(line, g.point[0] + 4, g.point[1] + 12 * i));
            }
          }
          c.restore();
        }),
      }),
    }];
  }
}

function distanceToSegment(px, py, x1, y1, x2, y2) {
  const dx = x2 - x1, dy = y2 - y1, len = dx * dx + dy * dy;
  const t = len === 0 ? 0 : Math.max(0, Math.min(1, ((px - x1) * dx + (py - y1) * dy) / len));
  return Math.hypot(px - (x1 + t * dx), py - (y1 + t * dy));
}
