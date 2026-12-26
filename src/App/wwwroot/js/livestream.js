import { S, store, call, on, h, t, toast, esc, bandBadge, bandColor, fmtDate, fmtTime, modeOf, num, BANDS } from './core.js';
import { callPill } from './flags.js';
import { work, remember, store2 } from './dxcommon.js';
import { workedCount, workedMatrix, workedList } from './worked.js';

// Livestream di Club Log: la pagina di Club Log in una cornice, accanto i miei QSO con quella stazione e i suoi spot del cluster
const BASE = 'https://clublog.org/livestream/';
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
    const spots = store.spots.filter(s => clean(s.call) === cur).slice(-12).reverse();
    side.replaceChildren(
      h('div', { class: 'card' }, h('h2', null, `${cur} ${t('nel tuo log')}`),
        h('div', { class: 'hint', style: 'margin-bottom:8px' }, mine.length ? workedCount(mine) : t('Nessun QSO con questa stazione')),
        ...workedMatrix(mine), mine.length ? workedList(mine) : null),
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
