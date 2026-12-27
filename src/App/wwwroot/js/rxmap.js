import { S, store, call, on, h, esc, bandColor, gridToLatLon, dist } from './core.js';
import { callStation } from './callstation.js';
import { greatCircle, nightPolygon } from './map.js';

const KEY = 'dxstation.rxmap', MIN = 15;
const opt = Object.assign({ heard: true, psk: true, pskMin: 60 }, (() => { try { return JSON.parse(localStorage.getItem(KEY)) || {}; } catch { return {}; } })());
const saveOpt = () => { try { localStorage.setItem(KEY, JSON.stringify(opt)); } catch { } };
// per quanto tempo restano sulla mappa le stazioni che mi hanno sentito (minuti)
const PSK_WIN = [[1, '1 min'], [15, '15 min'], [30, '30 min'], [60, '1 ora'], [120, '2 ore'], [360, '6 ore'], [1440, '24 ore']];
const winText = m => (PSK_WIN.find(w => w[0] === m) || [0, `${m} min`])[1];
// Rapporti di PSK Reporter: restano anche cambiando pagina, il servizio va interrogato al massimo ogni cinque minuti
const psk = { data: null, next: 0, busy: false, error: '' };

/** Mappa della pagina Ricevitore: stazioni ricevute, chi mi sente e stazione che sto collegando, sulla banda attuale. */
export function rxMap() {
  const box = h('div', { class: 'rxmapbox' });
  const chip = (key, cls, title) => h('button', { class: 'mapchip ' + cls, title, onclick: () => { opt[key] = !opt[key]; saveOpt(); draw(); loadPsk(); } });
  const cHeard = chip('heard', 'heard', 'Stazioni ricevute negli ultimi 15 minuti: clic per mostrarle o nasconderle');
  const cPsk = chip('psk', 'psk', '');
  // barra del tempo di permanenza di chi mi ha sentito
  const pskAt = h('span', { class: 'mapwinat' });
  const winBar = h('div', { class: 'mapwin' }, PSK_WIN.map(([m, l]) => h('button', { 'data-m': m, title: `Mostra chi ti ha sentito negli ultimi ${l}`, onclick: () => { opt.pskMin = m; saveOpt(); draw(); loadPsk(); } }, l)), pskAt);
  const dxBar = h('div', { class: 'mapdx hidden' });
  const el = h('section', { class: 'rxmap' }, box, h('div', { class: 'mapchips' }, cHeard, cPsk, winBar), dxBar);
  let map = null, layers = null, closed = false, tm = 0, dxShown = '', svg = null, homeAt = '';
  // durante un QSO la mappa inquadra le due stazioni; alla fine torna alla vista di prima
  let before = null, framed = '', backTm = 0;
  const css = n => getComputedStyle(document.documentElement).getPropertyValue(n).trim();
  const home = () => { const p = gridToLatLon(S.settings.grid); return p ? (Array.isArray(p) ? p : [p.lat, p.lon]) : null; };

  function start() {
    map = L.map(box, { worldCopyJump: true, minZoom: 1, maxZoom: 10, zoomSnap: .25, zoomControl: false, preferCanvas: true, doubleClickZoom: false, attributionControl: true }).setView([25, 10], 1);
    L.control.zoom({ position: 'bottomright' }).addTo(map); map.attributionControl.setPrefix('');
    L.tileLayer('https://tile.openstreetmap.org/{z}/{x}/{y}.png', { maxZoom: 19, attribution: '&copy; <a href="https://www.openstreetmap.org/copyright">OpenStreetMap</a>' }).addTo(map);
    svg = L.svg();
    layers = Object.fromEntries(['night', 'psk', 'heard', 'dx', 'home'].map(k => [k, L.layerGroup().addTo(map)]));
    night(); draw();
  }
  function night() { if (!layers) return; layers.night.clearLayers(); L.polygon(nightPolygon(new Date()), { stroke: false, fillColor: '#000', fillOpacity: .35, interactive: false }).addTo(layers.night); }

  async function loadPsk() {
    // un intervallo più lungo dei dati che ci sono si chiede subito (il motore rispetta comunque i 5 minuti del servizio)
    const short = psk.data && psk.data.seconds < opt.pskMin * 60;
    if (!opt.psk || psk.busy || closed || !S.settings.callsign || (Date.now() < psk.next && !short)) return;
    psk.busy = true; let wait = 310;
    try { const r = await call('psk.fetch', { seconds: opt.pskMin * 60 }); psk.data = r; psk.error = ''; wait = Math.max(r.nextIn, 30) + 5; } catch (e) { psk.error = e.message; }
    psk.busy = false; psk.next = Date.now() + wait * 1000; if (!closed) draw();
  }

  function draw() {
    tm = 0; if (!map || closed) return;
    const band = S.own.band, now = Date.now() / 1000, me = home();
    if (String(me) !== homeAt) {
      homeAt = String(me); layers.home.clearLayers();
      if (me) L.marker(me, { interactive: false, icon: L.divIcon({ className: '', html: '<div class="maphome"></div>', iconSize: [14, 14] }) }).addTo(layers.home);
    }
    // stazioni ricevute: la più recente per nominativo, le nuove più vive
    layers.heard.clearLayers(); const seen = new Map();
    for (const d of store.decodes) if (d.call && d.lat != null && d.band === band && now - d.ts < MIN * 60) seen.set(d.call, d);
    if (opt.heard) for (const d of seen.values()) {
      const age = Math.min(1, (now - d.ts) / (MIN * 60)), hot = now - d.ts < 20, c = d.newDxcc ? css('--new') : d.newBand ? css('--warn') : d.workedBand ? css('--muted') : css('--cyan');
      L.circleMarker([d.lat, d.lon], { radius: hot ? 5.5 : 4, color: hot ? '#fff' : c, weight: 1, fillColor: c, fillOpacity: .95 - age * .65, opacity: 1 - age * .6 })
        .bindTooltip(`<b class="mono">${esc(d.call)}</b> ${esc(d.grid)} · ${d.snr > 0 ? '+' : ''}${d.snr} dB<br>${esc(d.country)}`, { direction: 'top' })
        .on('dblclick', e => { L.DomEvent.stop(e); callStation({ id: d.id, call: d.call }); }).addTo(layers.heard);
    }
    cHeard.textContent = `${seen.size} ricevute`; cHeard.classList.toggle('off', !opt.heard);

    layers.psk.clearLayers(); let n = 0, far = null;
    for (const p of (psk.data && psk.data.callsign === (S.settings.callsign || '').toUpperCase() ? psk.data.reports : [])) {
      if (p.band !== band || p.lat == null || now - p.ts > opt.pskMin * 60) continue;
      n++; if (p.km != null && (!far || p.km > far.km)) far = p; if (!opt.psk) continue;
      if (me) L.polyline(greatCircle(me, [p.lat, p.lon], 40), { color: bandColor(band), weight: 1.2, opacity: .5, interactive: false }).addTo(layers.psk);
      L.circleMarker([p.lat, p.lon], { radius: 5, color: '#fff', weight: 2, fillColor: bandColor(band), fillOpacity: 1 })
        .bindTooltip(`<b class="mono">${esc(p.call)}</b> ${esc(p.grid)}<br>ti sente${p.snr != null ? ` a ${p.snr > 0 ? '+' : ''}${p.snr} dB` : ''}${p.km != null ? ' · ' + dist(p.km) : ''}<br>${new Date(p.ts * 1000).toISOString().slice(11, 16)} UTC`, { direction: 'top' }).addTo(layers.psk);
    }
    cPsk.textContent = !opt.psk ? 'Mi sentono' : psk.data ? `Mi sentono ${n}${far ? ' · ' + dist(far.km) : ''}` : psk.error ? 'PSK Reporter non disponibile' : 'PSK Reporter…';
    cPsk.title = psk.error || `Chi mi ha sentito negli ultimi ${winText(opt.pskMin)}, da PSK Reporter: clic per mostrarlo o nasconderlo`; cPsk.classList.toggle('off', !opt.psk);
    winBar.classList.toggle('hidden', !opt.psk);
    for (const b of winBar.querySelectorAll('button')) b.classList.toggle('active', +b.dataset.m === opt.pskMin);
    // da quando sono i dati: PSK Reporter si interroga ogni 5 minuti e chi ti riceve gli manda i rapporti con qualche minuto di ritardo
    const d = psk.data, hhmm = t => new Date(t * 1000).toISOString().slice(11, 16), waitMin = Math.max(0, Math.ceil((psk.next - Date.now()) / 60000));
    pskAt.textContent = !d ? '' : d.seconds < opt.pskMin * 60 ? `dati dell'ultima ${d.seconds >= 7200 ? d.seconds / 3600 + ' ore' : 'ora'}, il resto tra ${waitMin} min` : `agg. ${hhmm(d.fetchedAt)} UTC`;
    pskAt.title = d ? `Ultimo aggiornamento da PSK Reporter alle ${hhmm(d.fetchedAt)} UTC; il prossimo ${waitMin ? 'tra circa ' + waitMin + ' min' : 'a breve'}. Il servizio si interroga al massimo ogni 5 minuti e i rapporti di chi ti riceve arrivano con qualche minuto di ritardo.` : '';

    // stazione che sto collegando
    layers.dx.clearLayers(); const x = S.tx || {}, dx = x.dx || '', last = dx && store.decodes.findLast(d => d.call === dx && d.lat != null), g = dx && gridToLatLon(x.dxGrid || '');
    const at = g ? (Array.isArray(g) ? g : [g.lat, g.lon]) : last ? [last.lat, last.lon] : null;
    dxBar.classList.toggle('hidden', !dx);
    if (dx) {
      dxBar.className = 'mapdx' + (x.on ? ' on' : ''); dxBar.textContent = `${x.on ? '▲ TX' : x.armed ? '▼ RX' : '●'} ${dx}${last ? ' · ' + last.country : ''}${at && me ? ' · ' + dist(map.distance(me, at) / 1000) : ''}`;
      if (at) {
        if (me) L.polyline(greatCircle(me, at), { renderer: svg, className: 'dxline' + (x.on ? ' on' : x.armed ? ' rx' : ''), weight: 2.5, color: x.on ? '#f87171' : '#fbbf24', interactive: false }).addTo(layers.dx);
        L.marker(at, { icon: L.divIcon({ className: '', html: `<div class="mapdxdot${x.on ? ' on' : ''}"></div>`, iconSize: [18, 18] }), interactive: false }).bindTooltip(dx, { permanent: true, direction: 'top', className: 'mapdxlabel', offset: [0, -8] }).addTo(layers.dx);
        const live = !!(me && (x.on || x.armed));
        if (live && framed !== dx) {
          clearTimeout(backTm); backTm = 0; if (!before) before = { c: map.getCenter(), z: map.getZoom() }; framed = dx;
          map.flyToBounds(L.latLngBounds([me, at]).pad(.3), { maxZoom: 7, duration: .8 });
        } else if (!live && !before && dxShown !== dx && me) { const b = L.latLngBounds([me, at]); if (!map.getBounds().pad(-.08).contains(b)) map.fitBounds(b.pad(.35), { maxZoom: 5 }); }
      }
    }
    // QSO finito (o fermato): dopo qualche secondo si torna alla vista di prima
    if (before && !(dx && (x.on || x.armed)) && !backTm) backTm = setTimeout(() => { backTm = 0; const v = S.tx || {}; if (closed || !before || v.dx && (v.on || v.armed)) return; map.flyTo(before.c, before.z, { duration: .8 }); before = null; framed = ''; }, 4000);
    if (!dx || at) dxShown = dx;
  }
  const later = () => { if (!tm) tm = setTimeout(draw, 250); };
  const offs = [on('decode', later), on('tx', later), on('own', later), on('qso.added', later)]; document.addEventListener('tx-changed', later);
  const timer = setInterval(() => { night(); draw(); loadPsk(); }, 30000);
  // la mappa si crea quando il riquadro ha davvero una dimensione
  const ro = new ResizeObserver(() => { if (!box.clientWidth) return; if (!map) start(); else map.invalidateSize(); }); ro.observe(box);
  const first = setTimeout(loadPsk, 800);
  return { el, close() { closed = true; clearTimeout(first); clearTimeout(tm); clearTimeout(backTm); clearInterval(timer); ro.disconnect(); offs.forEach(f => f()); document.removeEventListener('tx-changed', later); if (map) map.remove(); } };
}
