// On Air (DXpedition ascoltate adesso) e DX Cluster (tutti gli spot): stessa tabella, filtri diversi.
import { S, store, call, on, h, t, esc, toast, BANDS, bandBadge, nav, dist } from './core.js';
import { callPill } from './flags.js';
import { remember, store2, left, logText, sidePanel, funnel, clock, work } from './dxcommon.js';

const COLS = '40px 60px 132px 44px 40px minmax(64px,1fr) minmax(60px,.9fr) 66px minmax(38px,.6fr) minmax(48px,1.2fr) 80px 98px';
const HEAD = ['UTC', 'kHz', 'DX', 'Banda', 'Modo', 'Paese', 'Nel tuo log', 'Termina', 'QSL', 'Commento', 'Spotter', ''];
const MODES = ['CW', 'SSB', 'FT8', 'FT4', 'RTTY'];
export const ONAIR = 15 * 60; // secondi: oltre, uno spot non vale più come "in aria"

function page(view, dxOnly) {
  view.classList.add('flush');
  const key = dxOnly ? 'onair' : 'cluster', f = remember(key, { bands: [], modes: [], from: '', to: '', all: false, news: false, q: '' });
  let timer = 0, sel = null, dx = new Map();
  const list = h('div', { class: 'vscroll' }), status = h('span', { class: 'muted' }), count = h('span', { class: 'muted' }), side = sidePanel();
  const save = () => { store2(key, f); draw(); };
  const chk = (k, label, title) => { const i = h('input', { type: 'checkbox', onchange: () => { f[k] = i.checked; save(); } }); i.checked = !!f[k]; return h('label', { class: 'chk', title }, i, label); };
  const kHz = (k, ph) => h('input', { class: 'mono', style: 'width:84px', placeholder: ph, value: f[k], oninput: e => { f[k] = e.target.value.trim(); save(); } });
  const btn = h('button', { onclick: async () => { try { await call(store.cluster.wanted || store.cluster.connected ? 'cluster.disconnect' : 'cluster.connect'); } catch (e) { toast(e.message, 'error'); } } });
  const fb = funnel('Bande', BANDS.map(b => b[0]).slice(0, 13), f.bands, save), fm = funnel('Modi', MODES, f.modes, save);
  view.append(
    h('div', { class: 'toolbar' }, fb, fm, kHz('from', 'da kHz'), kHz('to', 'a kHz'),
      h('input', { type: 'search', placeholder: 'Nominativo o paese', style: 'width:150px', value: f.q, oninput: e => { f.q = e.target.value.trim(); save(); } }),
      dxOnly ? chk('all', 'Mostra tutti gli spot', 'Anche le stazioni che non sono DXpedition annunciate') : null, chk('news', 'Solo novità', 'Paesi nuovi o nuovi su quella banda'), count,
      h('span', { class: 'right row' }, status, btn, h('button', { class: 'small ghost', onclick: () => nav('settings', { tab: 'dx' }) }, 'Nodi'))),
    h('div', { class: 'logbody' }, h('div', { class: 'logmain' }, h('div', { class: 'thead', style: `grid-template-columns:${COLS}` }, HEAD.map(x => h('span', null, t(x)))), list), side.el));

  const shown = () => {
    const now = Date.now() / 1000, lo = parseFloat(f.from) || 0, hi = parseFloat(f.to) || 1e9, q = f.q.toUpperCase();
    return store.spots.filter(s => (!dxOnly || f.all || s.dxp) && (!f.bands.length || f.bands.includes(s.band)) && (!f.modes.length || !s.mode || f.modes.includes(s.mode)) && s.freq >= lo && s.freq <= hi
      && (!f.news || s.newDxcc || s.newBand) && (!q || s.call.includes(q) || s.country.toUpperCase().includes(q)))
      .map(s => ({ s, live: now - s.ts <= ONAIR })).sort((a, b) => b.live - a.live || b.s.ts - a.s.ts || b.s.id - a.s.id).slice(0, 300);
  };
  function draw() {
    timer = 0; const c = store.cluster;
    btn.textContent = c.wanted || c.connected ? t('Scollega') : t('Collega'); btn.classList.toggle('primary', !c.wanted && !c.connected);
    status.textContent = c.connected ? (c.message || 'Collegato') : store.web ? 'Spot dal web (DXSummit)' : c.wanted ? (c.message || 'Connessione in corso…') : 'Non collegato';
    const items = shown(), live = items.filter(x => x.live).length; count.textContent = items.length ? `${live} in aria · ${items.length} righe` : '';
    if (!items.length) {
      list.replaceChildren(h('div', { class: 'empty' }, h('b', null, dxOnly && !f.all ? 'Nessuna DXpedition ascoltata di recente' : 'Nessuno spot'), dxOnly && !f.all && store.spots.length ? 'Gli spot delle altre stazioni si vedono con «Mostra tutti gli spot».' : c.connected || store.web ? 'In attesa dei primi spot…' : 'Premi «Collega» per ricevere gli spot dal DX cluster.'));
      return;
    }
    let gap = false;
    list.innerHTML = items.map(({ s, live }) => {
      const sep = !live && !gap && items[0].live ? '<div class="gapline">Oltre 15 minuti fa</div>' : ''; if (!live) gap = true;
      return `${sep}<div class="trow callable ${live ? '' : 'old'} ${s.newDxcc ? 'd-newdxcc' : s.newBand ? 'd-newband' : ''} ${s.key === sel ? 'sel' : ''}" data-key="${esc(s.key)}" style="grid-template-columns:${COLS}">
      <span class="utc">${clock(s.ts)}</span><span class="freq">${s.freq.toFixed(1)}</span><span>${callPill(s.call, s.dxcc, s.country)}${s.fav ? ' <b class="star">★</b>' : ''}</span>
      <span>${bandBadge(s.band)}</span><span>${esc(s.mode)}</span><span title="${s.km != null ? dist(s.km) + ' · ' + s.az + '°' : ''}">${esc(s.country)}</span><span>${logText(s.log)}</span><span>${s.dxp ? esc(left(s.end)) : ''}</span><span title="${esc(s.qsl)}">${esc(s.qsl)}</span>
      <span title="${esc(s.comment)}">${esc(s.comment)}</span><span><b class="cpill sp">${esc(s.spotter)}</b></span>
      <span>${s.newDxcc ? '<span class="badge new">Nuovo paese</span>' : s.newBand ? '<span class="badge warn">Nuova banda</span>' : s.worked ? '<span class="badge">Già a log</span>' : ''}</span></div>`;
    }).join('');
  }
  const schedule = () => { if (!timer) timer = setTimeout(draw, 400); };
  const pick = e => { const r = e.target.closest('.trow'); return r && store.spots.find(s => s.key === r.dataset.key); };
  list.addEventListener('click', e => { const s = pick(e); if (!s) return; sel = s.key; for (const r of list.querySelectorAll('.trow')) r.classList.toggle('sel', r.dataset.key === sel); side.show({ call: s.call, spot: s, dx: dx.get(s.call) }); });
  list.addEventListener('dblclick', e => { const s = pick(e); if (s) work(s.call, s.freq, s.band, s.mode); });
  const loadDx = () => call('dx.list').then(r => { dx = new Map(r.items.filter(d => d.status === 'active').map(d => [d.call, d])); }).catch(() => { });
  const offs = [on('spot', schedule), on('cluster.status', schedule), on('cluster.web', schedule), on('dx.changed', loadDx)], tick = setInterval(schedule, 30000);
  loadDx(); draw();
  return () => { offs.forEach(x => x()); clearInterval(tick); clearTimeout(timer); fb.dispose(); fm.dispose(); };
}
export const onair = view => page(view, true);
export default view => page(view, false);
