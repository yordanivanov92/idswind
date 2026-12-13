import { test } from 'node:test';
import assert from 'node:assert/strict';
import { GROUPS, filterRows, sortRows, changeClass } from '../../src/Ids.Web/wwwroot/overview.js';

const rows = [
  { symbol: 'BARC.L', name: 'Barclays', group: 'FTSE 100', year: -4.9, close: 413 },
  { symbol: '^FTSE', name: 'FTSE 100 Index', group: 'Indices', year: 12.1, close: 10976 },
  { symbol: 'HFD.L', name: 'Halfords', group: 'FTSE 250', year: null, close: 150 },
  { symbol: 'ISF.L', name: 'iShares Core FTSE 100', group: 'ETFs', year: 9.5, close: 900 },
];

test('groups come in the order the instrument list shows them', () => {
  assert.deepEqual(GROUPS, ['Indices', 'FTSE 100', 'FTSE 250', 'ETFs', 'Other']);
});

test('filter by group and by name or symbol, in any case', () => {
  assert.deepEqual(filterRows(rows, 'FTSE 100', '').map((r) => r.symbol), ['BARC.L']);
  assert.deepEqual(filterRows(rows, null, 'ftse').map((r) => r.symbol), ['^FTSE', 'ISF.L']);
  assert.deepEqual(filterRows(rows, null, 'hfd').map((r) => r.symbol), ['HFD.L']);
  assert.equal(filterRows(rows, null, '  ').length, 4);
});

test('sorting by a number puts instruments without one last, either way round', () => {
  assert.deepEqual(sortRows(rows, 'year', 'desc').map((r) => r.symbol), ['^FTSE', 'ISF.L', 'BARC.L', 'HFD.L']);
  assert.deepEqual(sortRows(rows, 'year', 'asc').map((r) => r.symbol), ['BARC.L', 'ISF.L', '^FTSE', 'HFD.L']);
});

test('sorting by name ignores case; by group follows the list order; the input is left alone', () => {
  assert.deepEqual(sortRows(rows, 'name', 'asc').map((r) => r.name), ['Barclays', 'FTSE 100 Index', 'Halfords', 'iShares Core FTSE 100']);
  assert.deepEqual(sortRows(rows, 'group', 'asc').map((r) => r.group), ['Indices', 'FTSE 100', 'FTSE 250', 'ETFs']);
  assert.equal(rows[0].symbol, 'BARC.L');
});

test('a change is coloured by its sign; nothing for no change or no value', () => {
  assert.equal(changeClass(1.2), 'up');
  assert.equal(changeClass(-0.1), 'down');
  assert.equal(changeClass(0), '');
  assert.equal(changeClass(null), '');
});

test('momentum and rank follow the 1-year change', async () => {
  const { COLUMNS } = await import('../../src/Ids.Web/wwwroot/overview.js');
  const keys = COLUMNS.map((c) => c.key);
  assert.deepEqual(keys.slice(keys.indexOf('year'), keys.indexOf('year') + 3), ['year', 'momentum', 'rank']);
  const m = COLUMNS.find((c) => c.key === 'momentum');
  assert.equal(m.show(12.346), '+12.35%');
  assert.equal(m.colour, true);
  assert.equal(COLUMNS.find((c) => c.key === 'rank').show(87), '87');
});
