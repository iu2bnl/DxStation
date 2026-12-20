import { S, store, call, on, h, t, esc, toast, select, BANDS, bandColor, fmtDate, gridToLatLon, nav, dist } from './core.js';
import { callStation } from './callstation.js';

const RAD = Math.PI / 180;
const opts = { live: true, log: true, night: true, grid: false, spots: false, dxcc: false, cq: false, itu: false, psk: false, band: '', minutes: 15 };
const zoneCache = {}; // confini delle zone, caricati una sola volta

// Posizione del sole → linea del terminatore (greyline)
function sunPosition(date) {
  const d = (date.getTime() - Date.UTC(2000, 0, 1, 12)) / 86400000;
  const g = ((357.529 + 0.98560028 * d) % 360) * RAD;
  const q = (280.459 + 0.98564736 * d) % 360;
  const L = (q + 1.915 * Math.sin(g) + 0.020 * Math.sin(2 * g)) * RAD;
  const e = (23.439 - 0.00000036 * d) * RAD;
  const dec = Math.asin(Math.sin(e) * Math.sin(L));
  const ra = Math.atan2(Math.cos(e) * Math.sin(L), Math.cos(L)) / RAD;
  const gmst = (((18.697374558 + 24.06570982441908 * d) % 24) + 24) % 24;
  let lon = ra - gmst * 15;
  lon = ((lon + 540) % 360) - 180;
  return { dec, lon };
}
export function nightPolygon(date) {
  const s = sunPosition(date), pts = [];
  const dec = Math.abs(s.dec) < 0.001 ? 0.001 : s.dec;
  for (let lon = -360; lon <= 360; lon += 2) {
    const ha = (lon - s.lon) * RAD;
    pts.push([Math.atan(-Math.cos(ha) / Math.tan(dec)) / RAD, lon]);
  }
  const pole = dec > 0 ? -90 : 90;
  pts.push([pole, 360], [pole, -360]);
  return pts;
}
// Arco di cerchio massimo tra due punti
export function greatCircle(a, b, n = 64) {
  const [la1, lo1, la2, lo2] = [a[0] * RAD, a[1] * RAD, b[0] * RAD, b[1] * RAD];
  const d = 2 * Math.asin(Math.sqrt(Math.sin((la2 - la1) / 2) ** 2 + Math.cos(la1) * Math.cos(la2) * Math.sin((lo2 - lo1) / 2) ** 2));
  if (d < 1e-6) return [a, b];
  const pts = []; let prev = null;
  for (let i = 0; i <= n; i++) {
    const f = i / n, A = Math.sin((1 - f) * d) / Math.sin(d), B = Math.sin(f * d) / Math.sin(d);
    const x = A * Math.cos(la1) * Math.cos(lo1) + B * Math.cos(la2) * Math.cos(lo2);
    const y = A * Math.cos(la1) * Math.sin(lo1) + B * Math.cos(la2) * Math.sin(lo2);
    const z = A * Math.sin(la1) + B * Math.sin(la2);
    let lon = Math.atan2(y, x) / RAD;
    if (prev != null) { while (lon - prev > 180) lon -= 360; while (lon - prev < -180) lon += 360; }
    prev = lon;
    pts.push([Math.atan2(z, Math.sqrt(x * x + y * y)) / RAD, lon]);
  }
  return pts;
}

export default function (view) {
  view.classList.add('flush');
  const mapEl = h('div', { id: 'map' });
  const info = h('span', { class: 'muted right' });
  const chk = (key, label) => {
    const c = h('input', { type: 'checkbox', onchange: () => { opts[key] = c.checked; refresh(); } });
    c.checked = opts[key];
    return h('label', { class: 'chk' }, c, label);
  };
  const band = select([['', t('Tutte le bande')], ...BANDS.map(b => b[0])], opts.band, { onchange: () => { opts.band = band.value; loadLog(); refresh(); } });
  const mins = select([[5, 'ultimi 5 min'], [15, 'ultimi 15 min'], [60, 'ultima ora'], [1440, 'ultime 24 ore']], opts.minutes,
    { onchange: () => { opts.minutes = +mins.value; refresh(); } });

  view.append(
    h('div', { class: 'toolbar' }, band, h('span', { class: 'muted' }, t('Stazioni ricevute') + ':'), mins, info),
    mapEl,
    h('div', { class: 'map-panel' },
      h('h3', null, 'Livelli'),
      chk('live', t('Stazioni ricevute')), chk('psk', 'Dove mi sentono (PSK Reporter)'), chk('log', t('QSO del log')), chk('spots', 'Spot DX cluster'),
      chk('night', t('Giorno / notte')), chk('grid', t('Griglia locatori')),
      chk('dxcc', 'Paesi DXCC'), chk('cq', 'Zone CQ'), chk('itu', 'Zone ITU'),
      h('h3', { style: 'margin-top:6px' }, 'Legenda'),
      h('div', { class: 'legend', style: 'flex-direction:column;align-items:flex-start;gap:4px' },
        h('span', null, h('i', { style: 'background:var(--new);border-radius:50%' }), 'Paese nuovo'),
        h('span', null, h('i', { style: 'background:var(--warn);border-radius:50%' }), 'Banda nuova'),
        h('span', null, h('i', { style: 'background:var(--cyan);border-radius:50%' }), 'Ricevuta'),
        h('span', null, h('i', { style: 'background:var(--muted);border-radius:50%' }), 'Già collegata'),
        h('span', null, h('i', { style: 'background:var(--cyan);border:2px solid #fff;border-radius:50%' }), 'Mi sente (bordo bianco, colore = banda)'),
        h('span', null, h('i', { style: 'border:2px solid var(--ok);background:none;border-radius:50%' }), 'QSO a log (colore = banda)'),
        h('span', null, h('i', { style: 'background:var(--ok);border-radius:2px' }), 'Paese confermato'),
        h('span', null, h('i', { style: 'background:var(--warn);border-radius:2px' }), 'Paese collegato'),
        h('span', null, h('i', { style: 'border:1px solid var(--muted);background:none;border-radius:2px' }), 'Paese mancante'))));

  const map = L.map(mapEl, { worldCopyJump: true, minZoom: 2, maxZoom: 12, zoomControl: true, preferCanvas: true }).setView([30, 10], 2);
  L.tileLayer('https://tile.openstreetmap.org/{z}/{x}/{y}.png', {
    maxZoom: 19, attribution: '&copy; <a href="https://www.openstreetmap.org/copyright">OpenStreetMap</a>',
  }).addTo(map);
  const layers = { night: L.layerGroup().addTo(map), cq: L.layerGroup().addTo(map), itu: L.layerGroup().addTo(map),
    grid: L.layerGroup().addTo(map), dxcc: L.layerGroup().addTo(map), log: L.layerGroup().addTo(map), psk: L.layerGroup().addTo(map),
    spots: L.layerGroup().addTo(map), live: L.layerGroup().addTo(map), path: L.layerGroup().addTo(map), home: L.layerGroup().addTo(map) };
  let logQsos = [], home = null;
  const css = name => getComputedStyle(document.documentElement).getPropertyValue(name).trim();

  function showPath(to, label) {
    layers.path.clearLayers();
    if (!home) return;
    if (!label) { L.polyline(greatCircle([home.lat, home.lon], to), { color: css('--accent2'), weight: 2, dashArray: '6 5' }).addTo(layers.path); return; }
    L.polyline(greatCircle([home.lat, home.lon], to), { color: css('--accent2'), weight: 2, dashArray: '6 5' }).addTo(layers.path);
    if (label) info.textContent = label;
  }

  function drawNight() {
    layers.night.clearLayers();
    if (!opts.night) return;
    L.polygon(nightPolygon(new Date()), { stroke: true, color: css('--accent2'), weight: 1, opacity: .6, fillColor: '#000', fillOpacity: .42, interactive: false }).addTo(layers.night);
  }

  function drawGrid() {
    layers.grid.clearLayers();
    if (!opts.grid) return;
    const z = map.getZoom(), b = map.getBounds();
    const fine = z >= 5; // quadrati 2°x1° da zoom 5, altrimenti campi 20°x10°
    const dLon = fine ? 2 : 20, dLat = fine ? 1 : 10;
    const w = Math.max(-180, Math.floor(b.getWest() / dLon) * dLon), e = Math.min(180, Math.ceil(b.getEast() / dLon) * dLon);
    const s = Math.max(-90, Math.floor(b.getSouth() / dLat) * dLat), n = Math.min(90, Math.ceil(b.getNorth() / dLat) * dLat);
    const style = { color: css('--accent2'), weight: fine ? .6 : 1, opacity: .55, interactive: false };
    for (let lon = w; lon <= e; lon += dLon) L.polyline([[s, lon], [n, lon]], style).addTo(layers.grid);
    for (let lat = s; lat <= n; lat += dLat) L.polyline([[lat, w], [lat, e]], style).addTo(layers.grid);
    if ((e - w) / dLon * (n - s) / dLat > 400) return;
    for (let lon = w; lon < e; lon += dLon) for (let lat = s; lat < n; lat += dLat) {
      const A = String.fromCharCode(65 + Math.floor((lon + 180) / 20)), B = String.fromCharCode(65 + Math.floor((lat + 90) / 10));
      const name = fine ? A + B + Math.floor(((lon + 180) % 20) / 2) + Math.floor((lat + 90) % 10) : A + B;
      L.marker([lat + dLat / 2, lon + dLon / 2], { interactive: false, icon: L.divIcon({ className: 'gridlabel', html: name, iconSize: [40, 14] }) }).addTo(layers.grid);
    }
  }

  function drawLog() {
    layers.log.clearLayers();
    if (!opts.log) return;
    for (const q of logQsos) {
      L.circleMarker([q.lat, q.lon], { radius: q.approx ? 3 : 4, color: bandColor(q.band), weight: 1.5, fillColor: bandColor(q.band), fillOpacity: q.confirmed ? .85 : .25 })
        .bindPopup(`<b class="mono">${esc(q.call)}</b><br>${esc(q.country)}<br>${fmtDate(q.date)} · ${esc(q.band)} ${esc(q.mode)}${q.grid ? ' · ' + esc(q.grid) : ''}${q.confirmed ? '<br>✔ confermato' : ''}`)
        .on('click', () => showPath([q.lat, q.lon], `${q.call} — ${q.country}`)).addTo(layers.log);
    }
  }

  // Il riquadro si apre dopo un attimo: così il secondo clic di un doppio clic trova ancora la stazione
  let clickTm = 0;
  function openLive(d, html) {
    clearTimeout(clickTm);
    clickTm = setTimeout(() => { showPath([d.lat, d.lon], `${d.call} — ${d.country}`); L.popup().setLatLng([d.lat, d.lon]).setContent(html).openOn(map); }, 300);
  }

  function drawLive() {
    layers.live.clearLayers();
    if (!opts.live) return 0;
    const now = Date.now() / 1000, maxAge = opts.minutes * 60;
    const seen = new Map();
    for (const d of store.decodes) {
      if (d.lat == null || !d.call || now - d.ts > maxAge) continue;
      if (opts.band && d.band !== opts.band) continue;
      seen.set(d.call, d); // tiene la più recente
    }
    for (const d of seen.values()) {
      const age = Math.min(1, (now - d.ts) / maxAge);
      const color = d.newDxcc ? css('--new') : d.newBand ? css('--warn') : d.workedBand ? css('--muted') : css('--cyan');
      L.circleMarker([d.lat, d.lon], { radius: d.newDxcc ? 7 : 5, color, weight: 1, fillColor: color, fillOpacity: Math.max(.15, .9 - age * .75), opacity: Math.max(.3, 1 - age * .7) })
        .on('click', () => openLive(d, `<b class="mono">${esc(d.call)}</b> ${esc(d.grid)}<br>${esc(d.country)}<br>${d.snr > 0 ? '+' : ''}${d.snr} dB · ${esc(d.band)}${d.approx ? '<br><i>posizione approssimata (centro del paese)</i>' : ''}
          <br><a href="#" data-call="${esc(d.call)}" data-id="${d.id || ''}">Chiama</a> · <a href="#" data-qso="${esc(d.call)}|${esc(d.grid)}|${esc(d.band)}">Inserisci QSO</a>`))
        .on('dblclick', e => { L.DomEvent.stop(e); clearTimeout(clickTm); map.closePopup(); showPath([d.lat, d.lon], `${d.call} — ${d.country}`); callStation({ id: d.id, call: d.call }); })
        .addTo(layers.live);
    }
    return seen.size;
  }

  function drawSpots() {
    layers.spots.clearLayers();
    if (!opts.spots) return;
    for (const s of store.spots.slice(-150)) {
      if (s.lat == null || (opts.band && s.band !== opts.band)) continue;
      L.circleMarker([s.lat, s.lon], { radius: 5, color: css('--info'), weight: 2, fillOpacity: 0 })
        .bindPopup(`<b class="mono">${esc(s.call)}</b> ${s.freq.toFixed(1)} kHz<br>${esc(s.country)}<br>${esc(s.comment)}<br><span class="muted">de ${esc(s.spotter)} ${s.time}Z</span>`).addTo(layers.spots);
    }
  }

  // Zone CQ / ITU: confini da file GeoJSON, con il numero della zona al centro
  const zoneDrawn = { cq: false, itu: false };
  async function drawZones(kind) {
    if (!opts[kind]) { layers[kind].clearLayers(); zoneDrawn[kind] = false; return; }
    if (zoneDrawn[kind]) return;
    zoneDrawn[kind] = true;
    try {
      if (!zoneCache[kind]) zoneCache[kind] = await (await fetch(`data/${kind}zones.geojson`)).json();
      if (disposed || !opts[kind]) { zoneDrawn[kind] = false; return; }
      const color = kind === 'cq' ? css('--info') : css('--new');
      L.geoJSON(zoneCache[kind], { style: { color, weight: 1.2, opacity: .8, fillOpacity: .03, interactive: false } }).addTo(layers[kind]);
      for (const f of zoneCache[kind].features) {
        const n = f.properties[`${kind}_zone_number`], loc = f.properties[`${kind}_zone_name_loc`];
        if (!loc) continue;
        L.marker([loc[0], loc[1]], { interactive: false, icon: L.divIcon({ className: 'zonelabel', html: `<span style="color:${color}">${n}</span>`, iconSize: [30, 16] }) }).addTo(layers[kind]);
      }
    } catch (e) { zoneDrawn[kind] = false; toast('Confini delle zone non disponibili: ' + e.message, 'error'); }
  }

  // Paesi DXCC: un segno per ogni entità, colorato secondo lo stato (confermato / collegato / mancante)
  let dxccKey = null;
  async function drawDxcc() {
    if (!opts.dxcc) { layers.dxcc.clearLayers(); dxccKey = null; return; }
    const key = 'b:' + opts.band;
    if (dxccKey === key) return;
    dxccKey = key;
    try {
      const ents = await call('map.entities', { band: opts.band });
      if (disposed || dxccKey !== key) return;
      layers.dxcc.clearLayers();
      let w = 0, c = 0;
      for (const e of ents) {
        if (e.status === 'C') c++; else if (e.status === 'W') w++;
        const color = e.status === 'C' ? css('--ok') : e.status === 'W' ? css('--warn') : css('--muted');
        const s = e.status ? 0.9 : 0.5; // mezzo lato del quadrato, in gradi
        L.rectangle([[e.lat - s, e.lon - s * 1.4], [e.lat + s, e.lon + s * 1.4]], { color, weight: 1, fillColor: color, fillOpacity: e.status ? .75 : 0, opacity: e.status ? 1 : .6 })
          .bindPopup(`<b>${esc(e.name)}</b><br><span class="mono">${esc(e.prefix)}</span> · DXCC ${e.dxcc} · ${esc(e.cont)}<br>CQ ${e.cq} · ITU ${e.itu}<br>${e.status === 'C' ? '✔ confermato' : e.status === 'W' ? 'collegato, non confermato' : 'mai collegato'}${opts.band ? ' in ' + esc(opts.band) : ''}`)
          .on('click', () => showPath([e.lat, e.lon], `${e.name} (${e.prefix})`)).addTo(layers.dxcc);
      }
      dxccInfo = ` · DXCC: ${c} confermati, ${w} collegati, ${ents.length - c - w} mancanti`;
      updateInfo();
    } catch (e) { dxccKey = null; toast(e.message, 'error'); }
  }
  let dxccInfo = '', liveCount = 0, disposed = false;
  function updateInfo() { info.textContent = `${liveCount} stazioni ricevute · ${logQsos.length} QSO sulla mappa${opts.dxcc ? dxccInfo : ''}${opts.psk ? pskInfo : ''}`; }

  // PSK Reporter: chi ha ricevuto il mio segnale nell'ultima ora (il servizio va interrogato al massimo ogni 5 minuti)
  let pskData = null, pskTimer = 0, pskLoading = false, pskInfo = '', pskNotBefore = 0;
  async function loadPsk() {
    if (!opts.psk || disposed || pskLoading) return;
    pskLoading = true;
    pskInfo = pskData ? pskInfo : ' · PSK Reporter: richiesta in corso…'; updateInfo();
    let wait = 310;
    try {
      const r = await call('psk.fetch');
      pskData = r; wait = Math.max(r.nextIn, 30) + 5;
    } catch (e) {
      if (!disposed) toast('PSK Reporter: ' + e.message, 'error');
      if (!pskData) pskInfo = ' · PSK Reporter non disponibile';
    }
    pskLoading = false;
    pskNotBefore = Date.now() + wait * 1000; // prossima richiesta non prima di così (anche dopo un errore)
    if (disposed) return;
    drawPsk();
  }
  function drawPsk() {
    layers.psk.clearLayers();
    if (!opts.psk) return;
    if (!pskLoading && Date.now() >= pskNotBefore) loadPsk(); // la mappa si aggiorna ogni minuto: qui parte il nuovo scarico quando è ora
    if (!pskData) return;
    const now = Date.now() / 1000, maxAge = Math.min(opts.minutes, 60) * 60;
    let far = null, n = 0;
    for (const p of pskData.reports) {
      if ((opts.band && p.band !== opts.band) || now - p.ts > maxAge) continue;
      n++;
      if (p.km != null && (!far || p.km > far.km)) far = p;
      const tm = new Date(p.ts * 1000).toISOString().slice(11, 16);
      L.circleMarker([p.lat, p.lon], { radius: 5.5, color: '#fff', weight: 1.5, fillColor: bandColor(p.band), fillOpacity: .95 })
        .bindPopup(`<b class="mono">${esc(p.call)}</b> ${esc(p.grid)}<br>${esc(p.country)}<br>ti ha ricevuto alle ${tm} UTC · ${esc(p.band)} ${esc(p.mode)}${p.snr != null ? '<br>segnale ' + (p.snr > 0 ? '+' : '') + p.snr + ' dB' : ''}${p.km != null ? '<br>' + dist(p.km) + ' · azimut ' + p.az + '°' : ''}${p.approx ? '<br><i>posizione approssimata (centro del paese)</i>' : ''}`)
        .on('click', () => showPath([p.lat, p.lon])).addTo(layers.psk);
    }
    if (far && home) L.polyline(greatCircle([home.lat, home.lon], [far.lat, far.lon]), { color: '#fff', weight: 1.5, opacity: .7, dashArray: '2 6', interactive: false }).addTo(layers.psk);
    pskInfo = n ? ` · Ti sentono ${n} stazioni, la più lontana ${far ? far.call + ' a ' + dist(far.km) : '—'}`
      : ` · PSK Reporter: nessuno ha ricevuto ${pskData.callsign} in questo intervallo`;
    updateInfo();
  }

  function refresh() {
    drawNight(); drawGrid(); drawLog(); drawSpots(); drawZones('cq'); drawZones('itu'); drawDxcc(); drawPsk();
    liveCount = drawLive();
    updateInfo();
  }

  async function loadLog() {
    try {
      const r = await call('map.qsos', { band: opts.band, limit: 5000 });
      logQsos = r.qsos; home = r.home;
      dxccKey = null; // lo stato dei paesi può essere cambiato
      layers.home.clearLayers();
      if (home) L.marker([home.lat, home.lon], { icon: L.divIcon({ className: '', html: '<div style="width:14px;height:14px;border-radius:50%;background:var(--accent2);border:2px solid #fff;box-shadow:0 0 6px #000"></div>', iconSize: [14, 14] }) })
        .bindPopup(`<b>${esc(S.settings.callsign || 'La tua stazione')}</b><br>${esc(S.settings.grid)}`).addTo(layers.home);
      refresh();
    } catch (e) { toast(e.message, 'error'); }
  }

  mapEl.addEventListener('click', e => {
    const k = e.target.closest('a[data-call]');
    if (k) { e.preventDefault(); map.closePopup(); callStation({ id: k.dataset.id, call: k.dataset.call }); return; }
    const a = e.target.closest('a[data-qso]');
    if (!a) return;
    e.preventDefault();
    const [c, g, b] = a.dataset.qso.split('|');
    nav('entry', { call: c, grid: g, band: b, mode: 'FT8' });
  });
  map.on('moveend zoomend', drawGrid);
  let pend = 0;
  const schedule = () => { if (!pend) pend = setTimeout(() => { pend = 0; refresh(); }, 600); };
  const offs = [on('decode', schedule), on('spot', schedule), on('qso.added', loadLog), on('log.changed', loadLog)];
  const timer = setInterval(refresh, 60000);
  const ro = new ResizeObserver(() => map.invalidateSize()); ro.observe(mapEl);
  loadLog();
  return () => { disposed = true; clearTimeout(clickTm); clearTimeout(pskTimer); offs.forEach(f => f()); clearInterval(timer); clearTimeout(pend); ro.disconnect(); map.remove(); };
}
