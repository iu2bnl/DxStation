import { S, store, call, on, h, t, toast, router, refreshInit, num, rigMode } from './core.js';
import dashboard from './dashboard.js';
import log from './log.js';
import entry from './entry.js';
import rx from './rx.js';
import cw from './cw.js';
import rtty from './rtty.js';
import sstv from './sstv.js';
import map from './map.js';
import cluster, { onair } from './cluster.js';
import { active, planned, dxmap } from './dxped.js';
import contest from './contest.js';
import contestcal from './contestcal.js';
import prop from './prop.js';
import livestream from './livestream.js';
import awardmaps, { marathon } from './awardmaps.js';
import awards from './awards.js';
import sync from './sync.js';
import applog from './applog.js';
import settings, { wizard } from './settings.js';
import { stopTx } from './tx.js';
import { askPending } from './station.js';
import { startEnglish, untranslated } from './i18n.js';
window.dxstationUntranslated = untranslated;
// gli errori dell'interfaccia finiscono nel registro del programma
let jsErrors = 0;
const noteJs = text => { if (++jsErrors <= 50) call('applog.js', { text }).catch(() => {}); };
window.addEventListener('error', e => /ResizeObserver loop/.test(e.message) || noteJs(`${e.message} (${(e.filename || '').split('/').pop()}:${e.lineno})`));
window.addEventListener('unhandledrejection', e => noteJs(String(e.reason && (e.reason.stack || e.reason.message) || e.reason)));

// [id, titolo, schermata, icona (Segoe MDL2 Assets), gruppo del menu, descrizione]
const VIEWS = [
  ['dashboard', 'Dashboard', dashboard, '\uE80F', 'STAZIONE', 'riepilogo del log e del ricevitore'],
  ['log', 'Log', log, '\uE8A5', 'STAZIONE', 'tutti i collegamenti, con filtri, importazione ed esportazione'],
  ['entry', 'Nuovo QSO', entry, '\uE710', 'STAZIONE', 'inserimento manuale per fonia, CW e altri modi'],
  ['rx', 'FT8-FT4-FT2', rx, '\uE720', 'STAZIONE', 'ricezione e trasmissione in FT8, FT4 e FT2 direttamente dalla scheda audio'],
  ['ssbcw', 'SSB-CW', cw, '\uE704', 'STAZIONE', 'fonia e CW: display e comandi della radio, nuovo QSO, lettura del CW e trasmissione da tastiera'],
  ['rtty', 'RTTY', rtty, '\uE8BD', 'STAZIONE', 'RTTY: lettura, trasmissione con i testi pronti (FSK o scheda audio) e nuovo QSO'],
  ['sstv', 'SSTV', sstv, '\uE722', 'STAZIONE', 'SSTV: immagini ricevute e trasmesse (Martin, Scottie, Robot, PD) e nuovo QSO'],
  ['map', 'Mappa', map, '\uE909', 'STAZIONE', 'stazioni ricevute, QSO del log e dove ti sentono'],
  ['cluster', 'DX Cluster', cluster, '\uE701', 'DX E CONTEST', 'tutti gli spot in tempo reale dai nodi scelti'],
  ['onair', 'On Air', onair, '\uE7F6', 'DX E CONTEST', 'DXpedition ascoltate adesso dai cluster'],
  ['active', 'Attive ora', active, '\uE768', 'DX E CONTEST', 'DXpedition in corso, con i giorni che restano'],
  ['planned', 'Pianificate', planned, '\uE787', 'DX E CONTEST', 'calendario delle prossime DXpedition'],
  ['dxmap', 'Mappa DXpedition', dxmap, '\uE774', 'DX E CONTEST', 'dove si trovano, con rotta e distanza da casa tua'],
  ['contest', 'Contest', contest, '\uE7C1', 'DX E CONTEST', 'inserimento veloce, doppi, moltiplicatori, punteggio e file Cabrillo'],
  ['contestcal', 'Calendario contest', contestcal, '\uE787', 'DX E CONTEST', 'contest italiani, europei e mondiali, con date e orari'],
  ['prop', 'Propagazione', prop, '\uE753', 'DX E CONTEST', 'le ore migliori per banda verso il paese che cerchi'],
  ['livestream', 'Livestream', livestream, '\uE714', 'DX E CONTEST', 'il log in diretta di una stazione su Club Log, con i tuoi QSO e gli spot'],
  ['awards', 'Diplomi', awards, '\uE734', 'DIPLOMI', 'tutti i diplomi, collegati e confermati'],
  ['awardmaps', 'Mappe dei diplomi', awardmaps, '\uE707', 'DIPLOMI', 'contee, province, prefetture, isole, castelli e parchi'],
  ['marathon', 'CQ Marathon', marathon, '\uE916', 'DIPLOMI', 'paesi e zone collegati nell\'anno'],
  ['sync', 'Sincronizzazione', sync, '\uE895', 'ALTRO', 'caricamento e conferme dei log online'],
  ['applog', 'Registro errori', applog, '\uE7BA', 'ALTRO', 'errori e avvisi del programma, dal più recente'],
  ['settings', 'Impostazioni', settings, '\uE713', 'ALTRO', 'stazione, radio, servizi e aspetto'],
];

const view = document.getElementById('view');
const navEl = document.getElementById('nav');
let current = null, cleanup = null, currentParams = null;

function go(name, params) {
  if (name === 'radio' || name === 'cw') name = 'ssbcw'; // le vecchie schede Radio e CW sono diventate una
  const v = VIEWS.find(x => x[0] === name) || VIEWS[0];
  if (cleanup) { try { cleanup(); } catch (e) { console.error(e); } }
  cleanup = null; current = v[0]; currentParams = params;
  view.className = '';
  view.replaceChildren();
  view.scrollTop = 0;
  document.getElementById('title').textContent = t(v[1]);
  document.getElementById('pageicon').textContent = v[3];
  document.getElementById('pagedesc').textContent = v[5];
  for (const b of navEl.querySelectorAll('[data-view]')) b.classList.toggle('active', b.dataset.view === v[0]);
  try { cleanup = v[2](view, params) || null; }
  catch (e) { console.error(e); view.append(h('div', { class: 'empty' }, h('b', null, 'Questa schermata ha avuto un problema'), e.message)); }
}
router.go = go;

const closed = new Set(); // gruppi del menu richiusi
function drawNav() {
  const find = document.getElementById('navsearch').value.trim().toLowerCase();
  const out = [];
  for (const g of [...new Set(VIEWS.map(v => v[4]))]) {
    const items = VIEWS.filter(v => v[4] === g && (!find || t(v[1]).toLowerCase().includes(find)));
    if (!items.length) continue;
    out.push(h('button', { class: 'ngroup' + (closed.has(g) && !find ? ' closed' : ''), onclick: () => { closed.has(g) ? closed.delete(g) : closed.add(g); drawNav(); } }, g),
      h('div', { class: 'nitems' }, items.map(v => h('button', { 'data-view': v[0], class: v[0] === current ? 'active' : '', onclick: () => go(v[0]) }, t(v[1])))));
  }
  navEl.replaceChildren(...out);
  document.getElementById('ver').textContent = 'v' + S.version;
  document.getElementById('mycall').replaceChildren(h('b', null, S.settings.callsign || '— — —'), S.settings.profile ? h('small', null, S.settings.profile) : '');
  document.getElementById('navfoot').textContent = `${num(S.count)} QSO a log`;
}

function drawStatus() {
  const o = S.own, txt = `${o.dialMHz.toFixed(3)} MHz ${o.mode}`;
  document.getElementById('topstatus').textContent = o.alive ? `${txt}${o.dxCall ? ' · DX ' + o.dxCall : ''}${o.tx ? ' · TX' : ''}` : o.listen ? 'Ascolto radio' : 'Ricevitore fermo';
  const items = [h('span', { class: 'item' }, h('span', { class: 'dot ' + (o.tx ? 'tx' : o.alive || o.listen ? 'ok' : '') }), o.alive ? `Ricevitore: ${txt}${o.tx ? ' · TX' : ''}` : o.listen ? 'Ascolto radio' : 'Ricevitore fermo')];
  if (S.rig.enabled) items.push(h('span', { class: 'item' }, h('span', { class: 'dot ' + (S.rig.connected ? 'ok' : 'warn') }), S.rig.connected ? `Radio: ${S.rig.freq.toFixed(3)} MHz ${rigMode(S.rig.mode)}` : 'Radio: non collegata'));
  items.push(h('span', { class: 'item', title: store.cluster.message || '' }, h('span', { class: 'dot ' + (store.cluster.connected ? 'ok' : store.web || store.cluster.wanted ? 'warn' : '') }), store.web && !store.cluster.connected ? 'DX cluster: dal web' : 'DX cluster'));
  if (S.psk && S.psk.on) items.push(h('span', { class: 'item', title: S.psk.error || '' }, h('span', { class: 'dot ' + (S.psk.error ? 'err' : S.psk.sent ? 'ok' : 'warn') }), `PSK Reporter: ${S.psk.sent} inviate`));
  if (S.pending && S.pending.length) items.push(h('span', { class: 'item', style: 'cursor:pointer', title: 'Apri', onclick: () => askPending(true) }, h('span', { class: 'dot warn' }), `${S.pending.length} QSO da confermare`));
  if (S.sync) {
    const q = S.sync.services.reduce((a, s) => a + s.queued, 0), blocked = S.sync.services.some(s => s.blocked);
    items.push(h('span', { class: 'item' }, h('span', { class: 'dot ' + (blocked ? 'err' : S.sync.busy ? 'tx' : q ? 'warn' : 'ok') }),
      blocked ? 'Upload: da controllare' : S.sync.busy ? 'Upload in corso…' : q ? `Upload: ${q} in coda` : 'Upload: tutto inviato'));
  }
  items.push(h('span', { class: 'item right mono' }, `${num(S.count)} QSO`));
  document.getElementById('statusbar').replaceChildren(...items);
}

function tickClock() {
  const d = new Date(), p = n => String(n).padStart(2, '0');
  const clock = document.getElementById('clock');
  clock.textContent = `${p(d.getUTCHours())}:${p(d.getUTCMinutes())}:${p(d.getUTCSeconds())}`;
  clock.title = `${d.getUTCFullYear()}-${p(d.getUTCMonth() + 1)}-${p(d.getUTCDate())} UTC`;
  document.getElementById('clockLocal').textContent = `${p(d.getHours())}:${p(d.getMinutes())}:${p(d.getSeconds())}`;
}

/** Indice geomagnetico planetario: più è alto, più la propagazione in HF è disturbata. */
async function drawKp() {
  const el = document.getElementById('kp'), k = await call('rig.kp').catch(() => null); el.classList.toggle('hidden', !k); if (!k) return;
  const g = k.kp >= 4.67 ? Math.min(5, Math.round(k.kp) - 4) : 0;
  el.className = 'kp ' + (g ? 'bad' : k.kp >= 3.67 ? 'mid' : 'good'); el.title = k.source && k.source !== 'NOAA' ? `Indice geomagnetico K da ${k.source}, aggiornato alle ${k.time} UTC` : `Indice geomagnetico stimato dal NOAA alle ${k.time} UTC`;
  el.replaceChildren('Kp ', h('b', null, Number.isInteger(k.kp) ? String(k.kp) : k.kp.toFixed(2)), ' ', h('small', null, g ? `tempesta G${g}` : k.kp >= 3.67 ? 'attivo' : 'calmo'));
}

async function start() {
  try { await refreshInit(); }
  catch (e) { document.body.innerHTML = `<div class="empty"><b>DxStation non riesce ad avviarsi</b>${e.message}</div>`; return; }
  if (S.settings.lang === 'en') startEnglish();
  try { store.decodes = await call('decodes.recent'); store.spots = await call('dx.spots'); } catch { }
  const pill = document.getElementById('mycall');
  pill.title = 'Clicca per cambiare profilo o dati di stazione';
  pill.addEventListener('click', () => go('settings', { tab: 'station' }));
  drawKp(); setInterval(drawKp, 300000);
  call('sync.status').then(s => { S.sync = s; drawStatus(); }).catch(() => {});

  // barra in alto e intestazione della pagina
  const $ = id => document.getElementById(id);
  $('btnMenu').onclick = () => $('sidebar').classList.toggle('hidden');
  $('btnTheme').onclick = async () => {
    const theme = S.settings.theme === 'light' ? 'dark' : 'light';
    try { await call('settings.theme', { theme }); } catch (e) { toast(e.message, 'error'); return; }
    S.settings.theme = theme; document.documentElement.dataset.theme = theme;
    if (['map', 'settings', 'dxmap', 'awardmaps', 'onair', 'cluster', 'active', 'planned'].includes(current)) go(current, currentParams); // colori della mappa e voce del tema
  };
  $('btnLog').onclick = () => go('log');
  $('btnSettings').onclick = () => go('settings');
  $('navsearch').oninput = drawNav;
  $('navsearch').onkeydown = e => {
    if (e.key === 'Enter') { const b = navEl.querySelector('[data-view]'); if (b) { e.target.value = ''; go(b.dataset.view); drawNav(); } }
    if (e.key === 'Escape') { e.target.value = ''; drawNav(); }
  };

  // la trasmissione si vede e si ferma da qualsiasi pagina
  const drawTx = () => { const b = $('btnStopTx'), x = S.tx; b.classList.toggle('hidden', !x || (!x.armed && !x.on)); b.classList.toggle('on', !!x && x.on); b.textContent = x && x.on ? '● IN ARIA · Ferma TX' : 'Ferma TX'; };
  $('btnStopTx').onclick = stopTx; drawTx(); document.addEventListener('tx-changed', drawTx);
  on('tx', x => { S.tx = x; drawTx(); });

  // eventi globali
  on('own', o => { S.own = o; drawStatus(); });
  on('rig', r => { S.rig = r; drawStatus(); });
  on('psk', p => { S.psk = p; drawStatus(); });
  on('qso.pending', l => { S.pending = l; drawStatus(); askPending(); });
  document.addEventListener('pending-changed', drawStatus);
  on('decode', d => { store.decodes.push(d); if (store.decodes.length > 1500) store.decodes.splice(0, 500); });
  on('spot', s => { const i = store.spots.findIndex(x => x.key === s.key); if (i >= 0) store.spots.splice(i, 1); store.spots.push(s); if (store.spots.length > 600) store.spots.splice(0, 200); });
  on('cluster.status', s => { store.cluster = s; drawStatus(); });
  on('cluster.web', w => { store.web = w; drawStatus(); });
  on('alert', a => { const el = toast(a.title + '\n' + a.text, 'dx', 12000); if (a.call) { el.style.cursor = 'pointer'; el.onclick = () => { el.remove(); go('onair'); }; } });
  on('dx.open', () => go('onair'));
  const drawUpdate = u => { const b = $('updbar'); b.classList.toggle('hidden', !u.version && !u.busy); b.replaceChildren(h('b', null, u.text), u.busy ? '' : h('span', { class: 'row right' }, h('button', { class: 'small primary', onclick: () => call('update.install').catch(e => toast(e.message, 'error')) }, 'Installa'), u.notes ? h('a', { class: 'btn small', href: u.notes, target: '_blank', rel: 'noopener' }, 'Novità') : null, h('button', { class: 'small ghost', onclick: () => call('update.skip').then(drawUpdate) }, 'Salta questa versione'))); };
  on('update', drawUpdate); call('update.status').then(drawUpdate).catch(() => { });
  on('toast', x => toast(x.text, x.kind, x.ms || 4500));
  on('backup', b => { if (b && b.cloudError) toast('Copia di sicurezza salvata sul PC, ma non nel cloud: ' + b.cloudError, 'warn', 10000); });
  on('sync', s => { S.sync = s; drawStatus(); });
  on('qso.added', () => { S.count++; drawNav(); drawStatus(); });
  on('log.changed', async () => { await refreshInit(); drawNav(); drawStatus(); });
  document.addEventListener('settings-changed', () => { drawNav(); drawStatus(); go(current, currentParams); });

  document.addEventListener('keydown', e => {
    if (!e.ctrlKey || e.altKey) return;
    const k = { n: 'entry', l: 'log', m: 'map', d: 'rx' }[e.key.toLowerCase()];
    if (k) { e.preventDefault(); go(k); }
  });

  setInterval(tickClock, 1000); tickClock();
  drawNav(); drawStatus();
  go('dashboard');
  if (!S.settings.setupDone) wizard(); else askPending();
}
start();
