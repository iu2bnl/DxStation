// Parti comuni alle pagine DXpedition, On Air e mappe dei diplomi.
import { S, call, h, esc, toast, nav, bandBadge, dist, bandOf, MODES } from './core.js';
import { callPill } from './flags.js';
import { loadQrzCard } from './qrzcard.js';

export const CONT = { EU: ['Europa', '#60a5fa'], AF: ['Africa', '#facc15'], AS: ['Asia', '#f87171'], NA: ['Nord America', '#34d399'], SA: ['Sud America', '#fb923c'], OC: ['Oceania', '#c084fc'], AN: ['Antartide', '#94a3b8'] };
export const contName = c => (CONT[c] || [c || '—'])[0];
export const contColor = c => (CONT[c] || ['', '#94a3b8'])[1];
export const p2 = n => String(n).padStart(2, '0');
export const ymd = d => `${d.getUTCFullYear()}${p2(d.getUTCMonth() + 1)}${p2(d.getUTCDate())}`;
export const dateOf = s => new Date(Date.UTC(+s.slice(0, 4), +s.slice(4, 6) - 1, +s.slice(6, 8)));
export const it = s => s ? `${s.slice(6, 8)}/${s.slice(4, 6)}/${s.slice(0, 4)}` : '?';
export const daysTo = s => Math.round((dateOf(s) - dateOf(ymd(new Date()))) / 864e5);
export const MONTHS = ['Gennaio', 'Febbraio', 'Marzo', 'Aprile', 'Maggio', 'Giugno', 'Luglio', 'Agosto', 'Settembre', 'Ottobre', 'Novembre', 'Dicembre'];
export const WEEK = ['lun', 'mar', 'mer', 'gio', 'ven', 'sab', 'dom'];
/** Giorni rimasti, scritti per esteso. */
export const left = end => { if (!end) return ''; const n = daysTo(end); return n < 0 ? 'finita' : n === 0 ? 'ultimo giorno' : n === 1 ? '1 giorno' : `${n} giorni`; };
export const remember = (key, def) => { try { return { ...def, ...JSON.parse(localStorage.getItem('dxstation.' + key)) }; } catch { return { ...def }; } };
export const store2 = (key, v) => { try { localStorage.setItem('dxstation.' + key, JSON.stringify(v)); } catch { } };
export const logText = s => !s ? '' : s[0] === '✓' ? `<b class="yes" title="Nominativo già a log">${esc(s)}</b>` : `<span class="muted" title="Paese già a log con un altro nominativo">${esc(s)}</span>`;

/** Cornice con una delle mappe (stessa origine): update(finestra) viene chiamata quando è pronta. */
export function frame(src, update, cls = 'mapframe') {
  const f = h('iframe', { class: cls, src: `maps/${src}${src.includes('?') ? '&' : '?'}lang=${S.settings.lang || 'it'}`, title: 'Mappa' });
  let ready = false;
  f.addEventListener('load', () => { const w = f.contentWindow, go = () => { if (ready) return; ready = true; update(w); }; if (w.mapReady) go(); else w.addEventListener('mapready', go); });
  f.run = fn => { if (ready) fn(f.contentWindow); };
  return f;
}
export const isDark = () => S.settings.theme !== 'light';

export const ext = (url, text) => h('a', { href: url, target: '_blank', rel: 'noopener' }, text);
export async function favorite(c) { try { const r = await call('dx.favorite', { call: c }); if (S.settings.dx) S.settings.dx.favorites = r.favorites; return r.favorites.split('\n').includes(c.toUpperCase()); } catch (e) { toast(e.message, 'error'); return null; } }

/** Modo della radio per uno spot; '' = non si cambia (modo sconosciuto, o per i digitali la scelta «Non cambiarlo» nelle Impostazioni). */
export function rigMode(mode, mhz, digi = 'data') {
  if (mode === 'SSB') return mhz < 10 && bandOf(mhz) !== '60m' ? 'LSB' : 'USB';
  if (['CW', 'RTTY', 'AM', 'FM'].includes(mode)) return mode;
  return ['FT8', 'FT4', 'FT2'].includes(mode) ? ({ data: 'PKTUSB', usb: 'USB' })[digi] || '' : '';
}
/** Sintonizza la radio (se collegata), frequenza e modo, e prepara il QSO. */
export function work(c, khz, band, mode) {
  const mhz = (khz / 1000).toFixed(4);
  const m = rigMode(mode, +mhz, (S.settings.rig || {}).mode);
  if (S.rig.connected) (m ? call('rig.recall', { mhz, mode: m }) : call('rig.setFreq', { mhz })).catch(e => toast(e.message, 'error'));
  nav('entry', { call: c, band: band || bandOf(mhz), freq: mhz, mode: MODES.includes(mode) ? mode : undefined });
}

/** Scheda laterale di una stazione: dati della DXpedition, mappa e QRZ.com. x: {call, dx?, spot?} */
export function sidePanel() {
  const info = h('div'), qrz = h('div'), el = h('aside', { class: 'preview dxside' });
  let cur = null, seq = 0, point = null;
  const draw = w => { if (!w || !w.setTheme) return; if (w.map && w.map.invalidateSize) w.map.invalidateSize(false); w.setTheme(isDark()); if (S.home) w.setHome(S.home); if (point) w.showDx(point); else w.clearDx(); };
  const mini = frame('minimap.html', draw, 'minimap');
  const empty = h('div', { class: 'muted' }, 'Seleziona una riga per vedere i dettagli.');
  el.append(empty, info, mini, qrz); mini.classList.add('hidden');
  return {
    el, get call() { return cur; },
    show(x) {
      const d = x.dx, s = x.spot, c = x.call, changed = c !== cur; cur = c; empty.classList.add('hidden');
      const src = d || s, row = (k, v) => v ? [h('dt', null, k), h('dd', null, v)] : null;
      const star = h('button', { class: 'small ghost', title: 'Preferita: negli avvisi e in evidenza', onclick: async () => { const on = await favorite(c); if (on !== null) star.textContent = on ? '★' : '☆'; } }, src.fav ? '★' : '☆');
      info.replaceChildren(h('div', { class: 'row' }, h('span', { html: callPill(c, src.dxcc, src.entity || src.country) }), h('b', null, src.entity || src.country || ''), h('span', { class: 'right' }, star)),
        h('dl', { class: 'kv', style: 'margin:10px 0' },
          d ? [row('Stato', h('span', { class: 'badge ' + (d.onair ? 'err' : d.status === 'active' ? 'ok' : 'info') }, d.onair ? 'On air' : STATUS[d.status])), row('Periodo', d.start || d.end ? `${it(d.start)} – ${it(d.end)}` : 'date da definire'), row('Bande', d.bands), row('Modi', d.modes), row('QSL', d.qsl), row('IOTA', d.iota)] : null,
          row('Continente', src.cont ? contName(src.cont) : ''), d && d.cq ? row('Zona CQ / ITU', `${d.cq} / ${d.itu}`) : null, row('Distanza', src.km != null ? `${dist(src.km)} · ${src.az}°` : ''),
          row('Nel tuo log', h('span', { html: logText(src.log) || 'mai collegata' })), d ? row('Fonti', d.sources.join(', ')) : null),
        d && d.info ? h('div', { class: 'hint', style: 'margin-bottom:8px;max-height:130px;overflow:auto' }, d.info) : '',
        h('div', { class: 'row links', style: 'margin-bottom:10px' }, d && d.url ? ext(d.url, 'Sito') : null, ext('https://www.qrz.com/db/' + encodeURIComponent(c), 'QRZ.com'), ext('https://www.hamqth.com/' + encodeURIComponent(c), 'HamQTH')),
        s ? h('div', { class: 'row', style: 'margin-bottom:10px' }, h('button', { class: 'primary', onclick: () => work(c, s.freq, s.band, s.mode) }, 'Prepara QSO')) : '',
        d && d.spots && d.spots.length ? h('div', { class: 'spotlist' }, h('h3', null, 'Ultimi spot'), d.spots.map(z => h('div', null, h('span', { class: 'utc' }, clock(z.ts)), h('span', { class: 'freq' }, z.freq.toFixed(1)), h('span', { html: bandBadge(z.band) }), z.mode, h('span', { class: 'muted' }, z.by)))) : '');
      point = src.lat != null ? { call: c, entity: src.entity || src.country, lat: src.lat, lon: src.lon } : null;
      mini.classList.toggle('hidden', !point); setTimeout(() => mini.run(draw), 30);
      if (changed) { const my = ++seq; qrz.replaceChildren(); setTimeout(() => { if (my === seq) loadQrzCard(qrz, c, () => my === seq); }, 350); }
    },
  };
}
export const STATUS = { active: 'Attiva', planned: 'Pianificata', undated: 'Senza date', ended: 'Finita' };
export const clock = ts => { const d = new Date(ts * 1000); return `${p2(d.getUTCHours())}:${p2(d.getUTCMinutes())}`; };

/** Elenco con scelta multipla (bande, modi): pulsante con finestrella. */
export function funnel(label, options, value, onchange) {
  const btn = h('button', { onclick: e => { e.stopPropagation(); box.classList.toggle('hidden'); } }), box = h('div', { class: 'funnel hidden', onclick: e => e.stopPropagation() });
  const paint = () => { btn.textContent = value.length ? `${label}: ${value.length > 3 ? value.length : value.join(' ')}` : `${label}: ${'tutte'}`; btn.classList.toggle('active', value.length > 0); };
  const set = v => { value.splice(0, value.length, ...v); paint(); for (const i of box.querySelectorAll('input')) i.checked = value.includes(i.value); onchange(value); };
  box.append(h('div', { class: 'row' }, h('button', { class: 'small ghost', onclick: () => set([]) }, 'Tutte')), ...options.map(o => { const i = h('input', { type: 'checkbox', value: o, onchange: () => set(options.filter(x => x === o ? i.checked : value.includes(x))) }); i.checked = value.includes(o); return h('label', { class: 'chk' }, i, o); }));
  const close = () => box.classList.add('hidden'); document.addEventListener('click', close); paint();
  const el = h('span', { class: 'funnelbox' }, btn, box); el.dispose = () => document.removeEventListener('click', close); return el;
}
