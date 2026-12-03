// ==UserScript==
// @name         Vinted Strict Search
// @namespace    vinted-strict-search
// @version      1.0.0
// @description  Hides Vinted search results whose title doesn't actually contain what you searched for (exact model numbers, exclude words).
// @match        https://www.vinted.com/*
// @match        https://www.vinted.co.uk/*
// @match        https://www.vinted.fr/*
// @match        https://www.vinted.de/*
// @match        https://www.vinted.es/*
// @match        https://www.vinted.it/*
// @match        https://www.vinted.nl/*
// @match        https://www.vinted.be/*
// @match        https://www.vinted.at/*
// @match        https://www.vinted.pl/*
// @match        https://www.vinted.lt/*
// @match        https://www.vinted.lv/*
// @match        https://www.vinted.ee/*
// @match        https://www.vinted.cz/*
// @match        https://www.vinted.sk/*
// @match        https://www.vinted.pt/*
// @match        https://www.vinted.lu/*
// @match        https://www.vinted.se/*
// @match        https://www.vinted.fi/*
// @match        https://www.vinted.dk/*
// @match        https://www.vinted.ro/*
// @match        https://www.vinted.hu/*
// @match        https://www.vinted.hr/*
// @match        https://www.vinted.gr/*
// @match        https://www.vinted.ie/*
// @match        https://www.vinted.si/*
// @match        https://www.vinted.bg/*
// @run-at       document-idle
// @grant        none
// ==/UserScript==

(function () {
  'use strict';

  // ---------- settings ----------
  const KEY = 'vss-settings-v1';
  const DEFAULTS = {
    enabled: true,
    showHidden: false, // fade hidden items instead of removing them, to see what was filtered
    lenient: true, // let "jacket" match "jackets"
    globalExclude: [], // phrases that hide an item in every search
    perSearch: {}, // normalized search text -> [phrases]
  };

  function loadSettings() {
    try {
      return Object.assign({}, DEFAULTS, JSON.parse(localStorage.getItem(KEY) || '{}'));
    } catch (e) {
      return Object.assign({}, DEFAULTS);
    }
  }
  function saveSettings() {
    localStorage.setItem(KEY, JSON.stringify(settings));
  }
  let settings = loadSettings();

  // ---------- text matching ----------
  // lowercases, strips accents, splits letters from digits ("ps5" -> "ps 5"),
  // turns punctuation into spaces.
  function norm(s) {
    return String(s || '')
      .toLowerCase()
      .normalize('NFD')
      .replace(/[̀-ͯ]/g, '')
      .replace(/ß/g, 'ss')
      .replace(/(\p{L})(\p{N})/gu, '$1 $2')
      .replace(/(\p{N})(\p{L})/gu, '$1 $2')
      .replace(/[^\p{L}\p{N}]+/gu, ' ')
      .trim();
  }
  function tokens(s) {
    const n = norm(s);
    return n ? n.split(' ') : [];
  }

  function buildHay(text) {
    const toks = tokens(text);
    const set = new Set(toks);
    // joined neighbours, so a search for "airmax" finds "air max"
    for (let i = 0; i < toks.length; i++) {
      let c = toks[i];
      for (let j = i + 1; j < Math.min(i + 3, toks.length); j++) {
        c += toks[j];
        set.add(c);
      }
    }
    return { toks, set, flat: ' ' + toks.join(' ') + ' ' };
  }

  function isWord(t) {
    return /^\p{L}{4,}$/u.test(t);
  }

  function tokenMatches(q, hay) {
    if (hay.set.has(q)) return true;
    // Numbers and short words must match exactly: "90" never matches "900" or "95".
    if (settings.lenient && isWord(q)) {
      for (const t of hay.toks) {
        if (!isWord(t)) continue;
        if (t.startsWith(q) && t.length - q.length <= 2) return true; // jacket -> jackets
        if (q.startsWith(t) && q.length - t.length <= 2) return true; // jeans -> jean
      }
    }
    return false;
  }

  // returns the search words that the listing is missing
  function missingWords(queryToks, hay) {
    const missing = [];
    for (let i = 0; i < queryToks.length; i++) {
      if (tokenMatches(queryToks[i], hay)) continue;
      // search split where the title is joined: "air max" vs "airmax"
      let ok = false;
      let c = queryToks[i];
      for (let j = i + 1; j < Math.min(i + 3, queryToks.length); j++) {
        c += queryToks[j];
        if (hay.set.has(c)) {
          i = j;
          ok = true;
          break;
        }
      }
      if (!ok) missing.push(queryToks[i]);
    }
    return missing;
  }

  function excludedBy(phrases, hay, queryFlat) {
    for (const p of phrases) {
      const n = norm(p);
      if (!n) continue;
      if (queryFlat.includes(' ' + n + ' ')) continue; // you searched for it, so don't exclude it
      if (hay.flat.includes(' ' + n + ' ')) return p;
    }
    return null;
  }

  // ---------- reading the page ----------
  function searchText() {
    return new URLSearchParams(location.search).get('search_text') || '';
  }

  const ITEM_RE = /\/items\/(\d+)(?:-([^/?#]*))?/;

  function itemId(a) {
    const m = (a.getAttribute('href') || '').match(ITEM_RE);
    return m ? m[1] : null;
  }

  // Find the grid cell that holds one listing.
  function cardFor(a) {
    const known = a.closest('.feed-grid__item, [data-testid^="product-item-id-"]');
    if (known) {
      const cell = known.closest('.feed-grid__item');
      return cell || known;
    }
    // Fallback: walk up while the parent holds only this one item.
    const id = itemId(a);
    let el = a;
    for (let depth = 0; depth < 6; depth++) {
      const p = el.parentElement;
      if (!p || p === document.body) break;
      if (p.querySelector('header, nav, input, h1')) break;
      const others = [...p.querySelectorAll('a[href*="/items/"]')].some((x) => {
        const xid = itemId(x);
        return xid && xid !== id;
      });
      if (others) break;
      el = p;
    }
    return el;
  }

  // Title text of a listing: words from the link slug + the title/brand
  // from the link's title attribute (or image alt). Prices, sizes and
  // condition are left out, so "90" can't match "£90.00".
  function listingText(card) {
    const parts = [];
    const link = card.matches('a[href*="/items/"]') ? card : card.querySelector('a[href*="/items/"]');
    if (link) {
      const m = (link.getAttribute('href') || '').match(ITEM_RE);
      if (m && m[2]) parts.push(decodeURIComponent(m[2]).replace(/-/g, ' '));
    }
    const titled = card.querySelector('[title]') || (card.hasAttribute('title') ? card : null);
    const img = card.querySelector('img[alt]');
    const desc = (titled && titled.getAttribute('title')) || (img && img.getAttribute('alt')) || '';
    if (desc) {
      // "Air Max 90 white, brand: Nike, condition: Very good, size: 42, £40.00, ..."
      const kv = desc.search(/,\s*[^,:]{2,30}:\s/);
      if (kv === -1) {
        parts.push(desc.replace(/[\d.,]+\s*\p{Sc}|\p{Sc}\s*[\d.,]+/gu, ' '));
      } else {
        parts.push(desc.slice(0, kv));
        const brand = desc.slice(kv).match(/^,\s*[^,:]{2,30}:\s*([^,]+)/);
        if (brand) parts.push(brand[1]);
      }
    } else if (!parts.length) {
      parts.push(card.innerText.replace(/[\d.,]+\s*\p{Sc}|\p{Sc}\s*[\d.,]+/gu, ' '));
    }
    return parts.join(' ');
  }

  // ---------- filtering ----------
  let stats = { total: 0, hidden: 0, missing: 0, excluded: 0 };

  function clearMarks() {
    document.querySelectorAll('[data-vss]').forEach((el) => {
      el.removeAttribute('data-vss');
      el.removeAttribute('data-vss-reason');
    });
  }

  function run() {
    const q = searchText();
    stats = { total: 0, hidden: 0, missing: 0, excluded: 0 };
    if (!settings.enabled || !q) {
      clearMarks();
      renderButton();
      return;
    }
    const queryToks = tokens(q);
    const queryFlat = ' ' + queryToks.join(' ') + ' ';
    const excludes = [...(settings.perSearch[norm(q)] || []), ...settings.globalExclude];

    const seen = new Set();
    for (const a of document.querySelectorAll('a[href*="/items/"]')) {
      const id = itemId(a);
      if (!id || seen.has(id)) continue;
      seen.add(id);
      const card = cardFor(a);
      const hay = buildHay(listingText(card));
      stats.total++;

      let reason = null;
      const miss = missingWords(queryToks, hay);
      if (miss.length) {
        reason = 'missing: ' + miss.join(', ');
        stats.missing++;
      } else {
        const ex = excludedBy(excludes, hay, queryFlat);
        if (ex) {
          reason = 'excluded: ' + ex;
          stats.excluded++;
        }
      }

      if (reason) {
        stats.hidden++;
        const mode = settings.showHidden ? 'dim' : 'hide';
        if (card.getAttribute('data-vss') !== mode) card.setAttribute('data-vss', mode);
        if (card.getAttribute('data-vss-reason') !== reason) card.setAttribute('data-vss-reason', reason);
      } else if (card.hasAttribute('data-vss')) {
        card.removeAttribute('data-vss');
        card.removeAttribute('data-vss-reason');
      }
    }
    renderButton();
  }

  // ---------- UI ----------
  const pageStyle = document.createElement('style');
  pageStyle.textContent = `
    [data-vss="hide"] { display: none !important; }
    [data-vss="dim"] { opacity: .35; position: relative; outline: 2px dashed #d33; outline-offset: -2px; }
    [data-vss="dim"]::after {
      content: attr(data-vss-reason); position: absolute; left: 4px; right: 4px; top: 4px; z-index: 5;
      background: #d33; color: #fff; font: 600 12px/1.3 system-ui, sans-serif; padding: 3px 6px; border-radius: 4px;
    }`;
  document.head.appendChild(pageStyle);

  const host = document.createElement('div');
  host.id = 'vss-host';
  const root = host.attachShadow({ mode: 'open' });
  root.innerHTML = `
    <style>
      * { box-sizing: border-box; font-family: system-ui, sans-serif; }
      .btn { position: fixed; left: 12px; bottom: 84px; z-index: 2147483646; border: 0; border-radius: 999px;
        padding: 10px 14px; font-size: 14px; font-weight: 600; color: #fff; background: #007782;
        box-shadow: 0 2px 10px rgba(0,0,0,.25); }
      .btn.off { background: #777; }
      .panel { position: fixed; left: 8px; right: 8px; bottom: 8px; z-index: 2147483647; max-height: 85vh; overflow: auto;
        background: #fff; color: #111; border-radius: 14px; padding: 16px; box-shadow: 0 4px 30px rgba(0,0,0,.35); font-size: 15px; }
      .panel[hidden] { display: none; }
      h2 { margin: 0 0 4px; font-size: 18px; }
      .muted { color: #666; font-size: 13px; margin: 0 0 12px; }
      label.row { display: flex; align-items: center; justify-content: space-between; gap: 12px; padding: 10px 0; border-top: 1px solid #eee; }
      input[type=checkbox] { width: 22px; height: 22px; accent-color: #007782; }
      .field { padding: 10px 0; border-top: 1px solid #eee; }
      .field b { display: block; margin-bottom: 2px; }
      textarea { width: 100%; min-height: 64px; font-size: 15px; padding: 8px; border: 1px solid #ccc; border-radius: 8px; }
      .actions { display: flex; gap: 8px; margin-top: 12px; }
      .actions button { flex: 1; padding: 12px; font-size: 15px; font-weight: 600; border-radius: 10px; border: 0; }
      .save { background: #007782; color: #fff; }
      .close { background: #eee; color: #111; }
    </style>
    <button class="btn" part="btn"></button>
    <div class="panel" hidden>
      <h2>Strict search</h2>
      <p class="muted stats"></p>
      <label class="row">Filter on <input type="checkbox" name="enabled"></label>
      <label class="row">Show hidden items faded (to check) <input type="checkbox" name="showHidden"></label>
      <label class="row">Allow plurals (jacket = jackets) <input type="checkbox" name="lenient"></label>
      <div class="field">
        <b>Hide if title contains — this search only</b>
        <p class="muted thisq"></p>
        <textarea name="perSearch" placeholder="e.g. 95, plus, kids"></textarea>
      </div>
      <div class="field">
        <b>Hide if title contains — every search</b>
        <p class="muted">Comma-separated. Phrases work too, e.g. "style", "not original", "replica".</p>
        <textarea name="globalExclude" placeholder="e.g. replica, style, inspired"></textarea>
      </div>
      <div class="actions">
        <button class="close">Close</button>
        <button class="save">Save</button>
      </div>
    </div>`;

  const btn = root.querySelector('.btn');
  const panel = root.querySelector('.panel');
  const $ = (sel) => root.querySelector(sel);
  const splitList = (s) =>
    s
      .split(/[,\n]/)
      .map((x) => x.trim())
      .filter(Boolean);

  function renderButton() {
    const q = searchText();
    host.style.display = q ? '' : 'none';
    if (!q) return;
    btn.classList.toggle('off', !settings.enabled);
    btn.textContent = settings.enabled ? `Filter: ${stats.hidden} hidden` : 'Filter: off';
    $('.stats').textContent = settings.enabled
      ? `Showing ${stats.total - stats.hidden} of ${stats.total} on this page. ` +
        `${stats.missing} didn't contain every word you searched, ${stats.excluded} had an excluded word.`
      : 'Filter is off.';
  }

  function openPanel() {
    const q = searchText();
    $('[name=enabled]').checked = settings.enabled;
    $('[name=showHidden]').checked = settings.showHidden;
    $('[name=lenient]').checked = settings.lenient;
    $('.thisq').textContent = `For "${q}". Comma-separated, e.g. "pro, mini" when you search "iphone 13".`;
    $('[name=perSearch]').value = (settings.perSearch[norm(q)] || []).join(', ');
    $('[name=globalExclude]').value = settings.globalExclude.join(', ');
    panel.hidden = false;
  }

  btn.addEventListener('click', () => (panel.hidden ? openPanel() : (panel.hidden = true)));
  $('.close').addEventListener('click', () => (panel.hidden = true));
  $('.save').addEventListener('click', () => {
    const q = norm(searchText());
    settings.enabled = $('[name=enabled]').checked;
    settings.showHidden = $('[name=showHidden]').checked;
    settings.lenient = $('[name=lenient]').checked;
    const per = splitList($('[name=perSearch]').value);
    if (per.length) settings.perSearch[q] = per;
    else delete settings.perSearch[q];
    settings.globalExclude = splitList($('[name=globalExclude]').value);
    saveSettings();
    panel.hidden = true;
    run();
  });

  document.body.appendChild(host);

  // ---------- keep up with infinite scroll and in-app navigation ----------
  let timer = null;
  const schedule = () => {
    clearTimeout(timer);
    timer = setTimeout(run, 150);
  };
  new MutationObserver((muts) => {
    if (muts.some((m) => m.target !== host && !host.contains(m.target))) schedule();
  }).observe(document.body, { childList: true, subtree: true });

  let lastUrl = location.href;
  setInterval(() => {
    if (location.href !== lastUrl) {
      lastUrl = location.href;
      panel.hidden = true;
      schedule();
    }
  }, 500);

  run();

  // exposed for testing
  window.__vss = { norm, buildHay, missingWords, excludedBy, run };
})();
