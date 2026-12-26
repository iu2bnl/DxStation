import { S, store, call, on, h, t, toast, esc, bandBadge, bandColor, fmtDate, fmtTime, modeOf, num, BANDS } from './core.js';
import { callPill } from './flags.js';
import { work, remember, store2 } from './dxcommon.js';

// Livestream di Club Log: la pagina di Club Log in una cornice, accanto i miei QSO con quella stazione e i suoi spot del cluster
const BASE = 'https://clublog.org/livestream/';
const ROWS = [['PHONE', 'Fonia'], ['CW', 'CW'], ['DATA', 'Digitali']];
const kind = m => { m = String(m || '').toUpperCase(); return ['SSB', 'USB', 'LSB', 'AM', 'FM', 'PHONE'].includes(m) ? 'PHONE' : m === 'CW' ? 'CW' : 'DATA'; };
const conf = q => q.lotw_qsl_rcvd === 'Y' || q.eqsl_qsl_rcvd === 'Y' || q.qsl_rcvd === 'Y' || q.app_qrzlog_status === 'C';
const clean = s => String(s || '').trim().toUpperCase().replace(/[^A-Z0-9/]/g, '');

export default function (view) {
  view.classList.add('flush');
  const opt = remember('livestream', { call: '' });
  const inp = h('input', { class: 'mono', placeholder: 'es. VK9XY', value: opt.call, style: 'width:150px;text-transform:uppercase', onkeydown: e => { if (e.key === 'Enter') open(inp.value); } });
  const chips = h('div', { class: 'lschips' }), frameBox = h('div', { class: 'lsframe' }), side = h('div', { class: 'lsside' });
  const head = h('div', { class: 'row lsbar' }, h('b', null, t('Stazione')), inp,
    h('button', { class: 'primary small', onclick: () => open(inp.value) }, t('Apri')),
    h('button', { class: 'small', title: 'Apre il livestream nel browser', onclick: () => cur && window.open(BASE + encodeURIComponent(cur)) }, t('Apri nel browser')),
    h('span', { class: 'muted right' }, t('Dati e pagina di clublog.org')));
  view.replaceChildren(h('div', { class: 'lspage' }, head, chips, h('div', { class: 'lsmain' }, frameBox, side)));
  let cur = '', dead = false, mine = [];

  async function loadChips() {
    let l = []; try { l = await call('livestreams'); } catch (e) { chips.replaceChildren(h('span', { class: 'muted' }, 'Elenco dei livestream non disponibile: ' + e.message)); return; }
    if (dead) return;
    chips.replaceChildren(h('span', { class: 'muted' }, t('In diretta su Club Log') + ':'), ...l.slice(0, 40).map(x => h('button', {
      class: 'small' + (x.call === cur ? ' active' : ''), title: `${num(x.qsos)} QSO · ultimo ${x.last} UTC`, onclick: () => open(x.call) }, x.call)));
  }

  async function open(c) {
    c = clean(c); if (!c) { toast(t('Scrivi un nominativo'), 'warn'); return; }
    cur = c; inp.value = c; store2('livestream', { call: c });
    frameBox.replaceChildren(h('iframe', { src: BASE + encodeURIComponent(c), title: 'Club Log livestream ' + c, referrerpolicy: 'no-referrer' }));
    for (const b of chips.querySelectorAll('button')) b.classList.toggle('active', b.textContent === c);
    await refreshMine();
  }
  async function refreshMine() {
    const c = cur; if (!c) return;
    try { const r = await call('qso.list', { search: c, limit: 1000, offset: 0 }); mine = r.rows.filter(q => String(q.call).toUpperCase() === c); } catch { mine = []; }
    if (!dead && cur === c) drawSide();
  }

  function drawSide() {
    if (!cur) { side.replaceChildren(h('div', { class: 'empty' }, h('b', null, t('Scegli una stazione')), t('Scrivi un nominativo o scegline uno in diretta'))); return; }
    const bands = BANDS.map(b => b[0]).filter(b => !['2190m', '630m', '1.25m', '33cm', '13cm', '9cm', '6cm', '3cm'].includes(b));
    const cellOf = (b, k) => { const l = mine.filter(q => q.band === b && kind(modeOf(q)) === k); return !l.length ? '' : l.some(conf) ? 'c' : 'w'; };
    const used = bands.filter(b => ['160m', '80m', '40m', '30m', '20m', '17m', '15m', '12m', '10m', '6m'].includes(b) || mine.some(q => q.band === b));
    const matrix = h('table', { class: 'lsmatrix' }, h('thead', null, h('tr', null, h('th'), used.map(b => h('th', null, b.replace('m', ''))))),
      h('tbody', null, ROWS.map(([k, l]) => h('tr', null, h('th', null, t(l)), used.map(b => { const s = cellOf(b, k); return h('td', { class: s, title: `${b} ${t(l)}: ${s === 'c' ? 'confermato' : s === 'w' ? 'collegato, non confermato' : 'non collegato'}` }); })))));
    const spots = store.spots.filter(s => clean(s.call) === cur).slice(-12).reverse();
    side.replaceChildren(
      h('div', { class: 'card' }, h('h2', null, `${cur} ${t('nel tuo log')}`),
        h('div', { class: 'hint', style: 'margin-bottom:8px' }, mine.length ? `${mine.length} QSO · ${mine.filter(conf).length} confermati` : t('Nessun QSO con questa stazione')),
        matrix, h('div', { class: 'row lslegend' }, h('span', { class: 'w' }), t('collegato'), h('span', { class: 'c' }), t('confermato')),
        mine.length ? h('table', { class: 'simple', style: 'margin-top:10px' }, h('tbody', null, mine.slice(0, 12).map(q => h('tr', null,
          h('td', { class: 'mono' }, fmtDate(q.qso_date)), h('td', { class: 'mono utc' }, fmtTime(q.time_on)), h('td', { html: bandBadge(q.band) }), h('td', null, modeOf(q)), h('td', { class: conf(q) ? 'yes' : 'muted' }, conf(q) ? '✓' : '—'))))) : null),
      h('div', { class: 'card', style: 'margin-top:12px' }, h('h2', null, t('Spot del cluster')),
        spots.length ? h('table', { class: 'simple' }, h('tbody', null, spots.map(s => h('tr', { style: 'cursor:pointer', title: 'Doppio clic: radio sulla frequenza e nuovo QSO', ondblclick: () => work(s.call, s.freq, s.band, s.mode) },
          h('td', { class: 'mono utc' }, s.time ? s.time.slice(0, 2) + ':' + s.time.slice(2) : ''), h('td', { class: 'mono freq' }, String(s.freq)), h('td', { html: bandBadge(s.band) }), h('td', null, s.mode || ''), h('td', { class: 'muted' }, s.spotter || '')))))
          : h('div', { class: 'muted' }, t('Nessuno spot recente di questa stazione'))));
  }

  const offs = [on('spot', s => { if (cur && clean(s.call) === cur) drawSide(); }), on('qso.added', refreshMine), on('qso.updated', refreshMine)];
  const timer = setInterval(loadChips, 120000);
  loadChips(); if (opt.call) open(opt.call); else drawSide();
  return () => { dead = true; clearInterval(timer); offs.forEach(f => f()); };
}
