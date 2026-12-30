// Nucleo dell'interfaccia: comunicazione con il motore, stato condiviso, utilità.

export const S = { settings: {}, secrets: {}, bands: [], own: { alive: false, mode: '', dialMHz: 0, band: '', dxCall: '' }, rig: {}, tx: null, count: 0, version: '', cty: {}, sync: null };
export const store = { decodes: [], spots: [], clusterLines: [], cluster: { connected: false, message: '', wanted: false }, web: false };

// ---------- ponte verso il motore (.NET via WebView2, oppure HTTP in sviluppo) ----------
const wv = window.chrome && window.chrome.webview;
const pending = new Map();
const subs = new Map();
let seq = 0;

function dispatch(msg) {
  if (!msg) return;
  if (msg.event) {
    (subs.get(msg.event) || []).slice().forEach(fn => { try { fn(msg.data); } catch (e) { console.error(e); } });
    return;
  }
  const p = pending.get(msg.id);
  if (!p) return;
  pending.delete(msg.id);
  if (msg.ok) p.res(msg.result); else p.rej(new Error(msg.error || 'Errore'));
}

if (wv) wv.addEventListener('message', e => dispatch(e.data));
else {
  const es = new EventSource('/events');
  es.onmessage = e => dispatch(JSON.parse(e.data));
}

export function call(cmd, args = {}) {
  const id = ++seq;
  return new Promise((res, rej) => {
    pending.set(id, { res, rej });
    const m = { id, cmd, args };
    if (wv) wv.postMessage(m);
    else fetch('/api', { method: 'POST', body: JSON.stringify(m) }).then(r => r.json()).then(dispatch)
      .catch(e => { pending.delete(id); rej(e); });
  });
}

export function on(ev, fn) {
  if (!subs.has(ev)) subs.set(ev, []);
  subs.get(ev).push(fn);
  return () => { const a = subs.get(ev); const i = a.indexOf(fn); if (i >= 0) a.splice(i, 1); };
}

// ---------- traduzioni ----------
const EN = {
  'Dashboard': 'Dashboard', 'Log': 'Logbook', 'Nuovo QSO': 'New QSO', 'Decodifiche': 'Decodes', 'Mappa': 'Map',
  'DX Cluster': 'DX Cluster', 'Diplomi': 'Awards', 'Sincronizzazione': 'Sync', 'Impostazioni': 'Settings',
  'Salva': 'Save', 'Annulla': 'Cancel', 'Chiudi': 'Close', 'Elimina': 'Delete', 'Modifica': 'Edit', 'Cerca…': 'Search…',
  'Tutte le bande': 'All bands', 'Tutti i modi': 'All modes', 'Importa ADIF': 'Import ADIF', 'Esporta ADIF': 'Export ADIF',
  'Esporta CSV': 'Export CSV', 'Nominativo': 'Callsign', 'Data': 'Date', 'Banda': 'Band', 'Modo': 'Mode', 'Nome': 'Name',
  'Locatore': 'Grid', 'Paese': 'Country', 'Frequenza (MHz)': 'Frequency (MHz)', 'RST dato': 'RST sent', 'RST ricevuto': 'RST rcvd',
  'Commento': 'Comment', 'Potenza (W)': 'Power (W)', 'Salva QSO': 'Save QSO', 'Pulisci': 'Clear', 'QSO totali': 'Total QSOs',
  'Paesi DXCC collegati': 'DXCC entities worked', 'Locatori collegati': 'Grids worked', 'QSO oggi': 'QSOs today',
  'QSO per banda': 'QSOs by band', 'QSO per modo': 'QSOs by mode', 'Ultimi 12 mesi': 'Last 12 months', 'Paesi più collegati': 'Top countries',
  'Ultimi QSO': 'Latest QSOs', 'Solo CQ': 'CQ only', 'Collega': 'Connect', 'Scollega': 'Disconnect', 'Stazione': 'Station',
  'Aspetto': 'Appearance', 'Tema': 'Theme', 'Lingua': 'Language', 'Scuro': 'Dark', 'Chiaro': 'Light', 'confermati': 'confirmed',
  'Nessun QSO nel log': 'No QSOs in the log', 'Già collegato': 'Worked before', 'Nuovo paese!': 'New country!',
  'Nuova banda': 'New band', 'Nuovo modo': 'New mode', 'Nuovo locatore': 'New grid', 'Distanza': 'Distance', 'Azimut': 'Bearing',
  'Stazioni ricevute': 'Stations heard', 'QSO del log': 'Logged QSOs', 'Giorno / notte': 'Day / night', 'Griglia locatori': 'Grid squares',
  'in attesa': 'waiting', 'in ascolto': 'listening', 'Confermati': 'Confirmed', 'Non confermati': 'Not confirmed', 'Tutti': 'All',
};
export function t(s) { return S.settings.lang === 'en' && EN[s] ? EN[s] : s; }

// ---------- DOM ----------
/** Zoom dell'interfaccia (CSS zoom sulla pagina): i trascinamenti misurano in punti dello schermo, le misure CSS no. */
export const uiZoom = () => parseFloat(document.documentElement.style.zoom) || 1;
/** Zoom scelto in Impostazioni > Aspetto. «Automatico»: sotto circa 1500×860 punti (Full HD con Windows al 125-150%,
 *  portatili, monitor piccoli) la pagina si rimpicciolisce fino al 75%, così waterfall e riquadri restano visibili. */
export function applyZoom() {
  const pref = String((S.settings && S.settings.ui && S.settings.ui.zoom) || 'auto'), fixed = parseFloat(pref);
  const z = pref !== 'auto' && fixed >= .5 && fixed <= 1.5 ? fixed : Math.max(.75, Math.min(1, Math.floor(Math.min(innerWidth / 1500, innerHeight / 860) * 20) / 20));
  const css = document.documentElement.style; if (Math.abs(z - 1) < .001) css.removeProperty('zoom'); else css.zoom = String(z);
  // vh e vw non seguono lo zoom: le misure della pagina usano --vh e --vw, un centesimo della finestra in punti CSS
  css.setProperty('--vh', innerHeight / z / 100 + 'px'); css.setProperty('--vw', innerWidth / z / 100 + 'px');
}
{ let t = 0; addEventListener('resize', () => { clearTimeout(t); t = setTimeout(applyZoom, 200); }); }

export function h(tag, attrs, ...kids) {
  const el = document.createElement(tag);
  attrs = attrs || {};
  for (const [k, v] of Object.entries(attrs)) {
    if (v == null || v === false || k === 'value') continue;
    if (k === 'class') el.className = v;
    else if (k === 'html') el.innerHTML = v;
    else if (k.startsWith('on')) el.addEventListener(k.slice(2), v);
    else el.setAttribute(k, v === true ? '' : v);
  }
  for (const c of kids.flat(Infinity)) {
    if (c == null || c === false) continue;
    el.append(c.nodeType ? c : document.createTextNode(String(c)));
  }
  if (attrs.value != null) el.value = attrs.value;
  return el;
}
export const esc = s => String(s ?? '').replace(/[&<>"']/g, c => ({ '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;', "'": '&#39;' }[c]));

// ---------- bande e formati ----------
export const BANDS = [
  ['160m', 1.8, 2.0, 1.84], ['80m', 3.5, 4.0, 3.573], ['60m', 5.06, 5.45, 5.357], ['40m', 7.0, 7.3, 7.074], ['30m', 10.1, 10.15, 10.136],
  ['20m', 14.0, 14.35, 14.074], ['17m', 18.068, 18.168, 18.1], ['15m', 21.0, 21.45, 21.074], ['12m', 24.89, 24.99, 24.915],
  ['10m', 28.0, 29.7, 28.074], ['6m', 50.0, 54.0, 50.313], ['4m', 70.0, 71.0, 70.154], ['2m', 144.0, 148.0, 144.174],
  ['70cm', 420.0, 450.0, 432.174], ['23cm', 1240.0, 1300.0, 1296.174],
];
export const MODES = ['SSB', 'CW', 'FM', 'AM', 'FT8', 'FT4', 'FT2', 'RTTY', 'PSK31', 'JT65', 'JS8', 'SSTV', 'DIGITALVOICE'];
const BAND_COLORS = { '160m': '#a78bfa', '80m': '#818cf8', '60m': '#60a5fa', '40m': '#38bdf8', '30m': '#22d3ee', '20m': '#2dd4bf', '17m': '#4ade80',
  '15m': '#a3e635', '12m': '#facc15', '10m': '#fb923c', '6m': '#f87171', '4m': '#f472b6', '2m': '#e879f9', '70cm': '#c084fc', '23cm': '#d4d4d8' };
export const bandColor = b => BAND_COLORS[b] || '#94a3b8';
export const bandBadge = b => b ? `<span class="band" style="background:${bandColor(b)}">${esc(b)}</span>` : '';
export function bandOf(mhz) { const f = parseFloat(String(mhz).replace(',', '.')); const b = BANDS.find(x => f >= x[1] && f <= x[2]); return b ? b[0] : ''; }
export const fmtDate = d => d && d.length >= 8 ? `${d.slice(0, 4)}-${d.slice(4, 6)}-${d.slice(6, 8)}` : (d || '');
export const fmtTime = s => s && s.length >= 4 ? `${s.slice(0, 2)}:${s.slice(2, 4)}` : (s || '');
/** Modo della radio con il nome che compare sul suo schermo. */
export const rigMode = m => ({ PKTUSB: 'DATA-U', PKTLSB: 'DATA-L', PKTFM: 'DATA-FM' })[m] || m || '';
export const modeOf = q => q.submode || q.mode || '';
export const isConfirmed = q => q.lotw_qsl_rcvd === 'Y' || q.qsl_rcvd === 'Y' || q.eqsl_qsl_rcvd === 'Y';
export function utcNow() {
  const d = new Date(), p = n => String(n).padStart(2, '0');
  return { date: `${d.getUTCFullYear()}${p(d.getUTCMonth() + 1)}${p(d.getUTCDate())}`, time: `${p(d.getUTCHours())}${p(d.getUTCMinutes())}${p(d.getUTCSeconds())}` };
}
export const num = n => Number(n || 0).toLocaleString('it-IT');
/** Distanza nell'unità scelta. */
export const dist = km => S.settings.ui && S.settings.ui.miles ? `${num(Math.round(km * 0.621371))} mi` : `${num(Math.round(km))} km`;
export function gridToLatLon(g) {
  if (!/^[A-Ra-r]{2}\d{2}([A-Xa-x]{2})?$/.test(g || '')) return null;
  g = g.toUpperCase();
  let lon = (g.charCodeAt(0) - 65) * 20 - 180 + (+g[2]) * 2, lat = (g.charCodeAt(1) - 65) * 10 - 90 + (+g[3]);
  if (g.length >= 6) { lon += (g.charCodeAt(4) - 65) * 5 / 60 + 2.5 / 60; lat += (g.charCodeAt(5) - 65) * 2.5 / 60 + 1.25 / 60; }
  else { lon += 1; lat += 0.5; }
  return [lat, lon];
}

// ---------- notifiche e finestre ----------
export function toast(text, kind = 'info', ms = 4500) {
  const el = h('div', { class: 'toast ' + kind }, text);
  document.getElementById('toasts').append(el);
  setTimeout(() => el.remove(), ms); return el;
}

export function openModal(dialog) {
  const m = document.getElementById('modal');
  m.replaceChildren(dialog);
  m.classList.remove('hidden');
  const first = dialog.querySelector('input, select, textarea, button.primary');
  if (first) setTimeout(() => first.focus(), 30);
}
export function closeModal() { const m = document.getElementById('modal'); m.classList.add('hidden'); m.replaceChildren(); }
document.addEventListener('keydown', e => {
  const m = document.getElementById('modal');
  if (e.key === 'Escape' && !m.classList.contains('hidden') && !m.querySelector('[data-locked]')) closeModal();
});

export function confirmDialog(title, text, okLabel = 'OK', danger = false) {
  return new Promise(res => {
    openModal(h('div', { class: 'dialog narrow' },
      h('header', null, title),
      h('div', { class: 'body' }, text),
      h('footer', null,
        h('button', { onclick: () => { closeModal(); res(false); } }, t('Annulla')),
        h('button', { class: danger ? 'primary danger-bg' : 'primary', onclick: () => { closeModal(); res(true); } }, okLabel))));
  });
}

export function download(name, text) {
  const a = h('a', { href: URL.createObjectURL(new Blob([text], { type: 'text/plain;charset=utf-8' })), download: name });
  document.body.append(a); a.click();
  setTimeout(() => { URL.revokeObjectURL(a.href); a.remove(); }, 2000);
}

export function field(label, input, cls = '') { return h('label', { class: 'f ' + cls }, label, input); }
export function select(options, value, attrs = {}) {
  return h('select', { ...attrs, value }, options.map(o => Array.isArray(o) ? h('option', { value: o[0] }, o[1]) : h('option', { value: o }, o)));
}
export function bars(items, max) {
  max = max || Math.max(1, ...items.map(i => i.n));
  return h('div', { class: 'bars' }, items.map(i => h('div', { class: 'bar' },
    h('span', { class: 'mono' }, i.k),
    h('div', { class: 'track' }, h('div', { class: 'fill', style: `width:${Math.max(1, i.n / max * 100)}%;${i.color ? 'background:' + i.color : ''}` })),
    h('span', { class: 'v' }, num(i.n)))));
}

// ---------- navigazione ----------
export const router = { go: () => {} };
export const nav = (name, params) => router.go(name, params);
export async function refreshInit() {
  const r = await call('init');
  Object.assign(S, { settings: r.settings, secrets: r.secrets, bands: r.bands, own: r.own, rig: r.rig, tx: r.tx, count: r.count, version: r.version, cty: r.cty, dataDir: r.dataDir, limits: r.limits, pending: r.pending, psk: r.psk });
  store.cluster = { connected: r.cluster.connected, message: r.cluster.message, wanted: r.cluster.wanted }; store.web = r.cluster.web;
  const ll = gridToLatLon(r.settings.grid); S.home = ll ? { lat: ll[0], lon: ll[1], call: r.settings.callsign, locator: r.settings.grid } : null;
  document.documentElement.dataset.theme = S.settings.theme === 'light' ? 'light' : 'dark'; applyZoom();
  const ui = S.settings.ui || {}, css = document.documentElement.style, font = (n, v, fb) => v ? css.setProperty(n, `"${v}", ${fb}`) : css.removeProperty(n);
  font('--sans', ui.font, '"Segoe UI", sans-serif'); font('--decfont', ui.decFont, 'Consolas, monospace');
  css.setProperty('--fs', Math.min(20, Math.max(10, ui.fontSize || 13)) + 'px'); css.setProperty('--decfs', Math.min(22, Math.max(10, ui.decSize || 13)) - 1 + 'px');
  document.documentElement.lang = S.settings.lang === 'en' ? 'en' : 'it';
  return r;
}
