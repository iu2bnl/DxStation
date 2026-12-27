import { S, store, call, rigMode, on, h, t, toast, select } from './core.js';
import decodes from './decodes.js';
import { txPanel, rxPane, setTx } from './tx.js';
import { waterfall } from './waterfall.js';
import { rxMap } from './rxmap.js';
import { rxQrz } from './rxqrz.js';
import { splitter, maximizer } from './panes.js';

// Frequenze abituali (MHz) per banda e modo
const FREQS = {
  FT8: { '160m': 1.840, '80m': 3.573, '60m': 5.357, '40m': 7.074, '30m': 10.136, '20m': 14.074, '17m': 18.100, '15m': 21.074, '12m': 24.915, '10m': 28.074, '6m': 50.313, '4m': 70.154, '2m': 144.174, '70cm': 432.174 },
  FT4: { '80m': 3.575, '40m': 7.0475, '30m': 10.140, '20m': 14.080, '17m': 18.104, '15m': 21.140, '12m': 24.919, '10m': 28.180, '6m': 50.318, '2m': 144.170 },
  FT2: { '160m': 1.843, '80m': 3.578, '60m': 5.360, '40m': 7.052, '30m': 10.144, '20m': 14.084, '17m': 18.108, '15m': 21.144, '12m': 24.923, '10m': 28.184 },
};
export default function (view) {
  view.classList.add('flush', 'rxpage');
  let st = null, disposed = false, bins = 2048, maxHz = 4000;
  const run = h('button', { class: 'primary', onclick: toggle });
  const dev = h('select', { title: 'Ingresso audio', style: 'max-width:170px', onchange: () => set({ device: dev.value }) });
  const chan = select([['left', 'Sinistro'], ['right', 'Destro'], ['both', 'Entrambi']], 'left', { title: 'Canale audio', onchange: () => set({ channel: chan.value }) });
  const modes = h('div', { class: 'seg' }, ['FT8', 'FT4', 'FT2'].map(m => h('button', { 'data-mode': m, onclick: () => changeMode(m) }, m)));
  const band = h('select', { title: 'Frequenza', onchange: () => band.value && set({ dial: FREQS[st.mode][band.value] }) });
  const dial = h('input', { class: 'mono', style: 'width:130px', title: 'Frequenza della radio (MHz)', onchange: () => {
    const v = parseFloat(dial.value.replace(',', '.'));
    if (v > 0.1 && v < 10000) set({ dial: v }); else { toast('Frequenza non valida', 'warn'); draw(); }
  } });
  const meter = h('div', { class: 'meter', title: 'Livello audio' }, h('i'));
  const level = h('span', { class: 'mono muted', style: 'min-width:54px' });
  const info = h('span', { class: 'muted right' });
  const prog = h('i');
  const wf = waterfall((f, rx) => { if (rx) setTx({ rxFreq: f }); else if (f >= 200 && f <= 3000) setTx({ freq: f }); });
  const note = h('div', { class: 'wfnote' }), rig = h('div', { class: 'rigbar hidden' });
  const list = h('div', { class: 'rxlist' });
  const lamp = h('i', { class: 'lamp' }), clock = h('span', { class: 'mono rxclock' }), ptext = h('span');
  const per = h('button', { class: 'period', title: 'Intervalli in cui trasmetti: clic per cambiare', onclick: () => setTx({ parity: 1 - (S.tx.armed ? S.tx.parity : S.tx.settings.parity) }) });
  const avg = new Float32Array(4096); let avgN = 0; // attività media per frequenza, per trovare un posto libero
  const panel = txPanel(() => {
    if (avgN < 30) return 0;
    const hz = maxHz / bins, w = Math.ceil((st.mode === 'FT8' ? 50 : st.mode === 'FT4' ? 90 : 180) / hz), cost = []; let best = 0, low = Infinity;
    for (let f = 500; f <= 2500; f += 10) { const a = Math.floor(f / hz); let c = 0; for (let k = a - 2; k < a + w + 2; k++) c += avg[k]; c += Math.abs(f - 1500) * 0.0005 * w; if (c < low) { low = c; best = f; } }
    return best;
  });
  const rx = rxPane(), bar = h('div', { class: 'slotbar' }, prog, ptext);
  const act = h('section', { class: 'rxcol' }, h('header', null, 'Attività di banda'), list), side = h('div', { class: 'rxside' }), cols = h('div', { class: 'rxcols' });
  // la mappa si può nascondere: la scelta resta
  const MAPKEY = 'dxstation.rxmap.on', top = h('div', { class: 'rxtop' }, wf.el); let map = null;
  const mapBtn = h('button', { class: 'small', title: 'Mostra o nasconde la mappa', onclick: () => { try { localStorage.setItem(MAPKEY, map ? '0' : '1'); } catch { } showMap(!map); } }, 'Mappa');
  const mapSplit = splitter('map', { vertical: true, before: () => wf.el, after: () => map.el, min: 260, minAfter: 220, apply: r => top.style.setProperty('--wfw', String(r || 1.6)) });
  mapSplit.classList.add('wfmap');
  const mapGrip = splitter('maph', { before: () => (map || qrz).el, min: 140, apply: p => top.style.setProperty('--maph', (p || 300) + 'px') });
  mapGrip.classList.add('topgrip');
  // scheda QRZ della stazione che si sta collegando, a destra della mappa: larghezza fissa, bordo da trascinare
  const QRZKEY = 'dxstation.rxqrz.on'; let qrz = null;
  const qrzBtn = h('button', { class: 'small', title: 'Mostra o nasconde la scheda QRZ della stazione che stai collegando', onclick: () => { try { localStorage.setItem(QRZKEY, qrz ? '0' : '1'); } catch { } showQrz(!qrz); } }, 'QRZ');
  const qrzSplit = splitter('qrzw', { vertical: true, px: true, before: () => map ? map.el : wf.el, after: () => qrz.el, min: 260, minAfter: 240, max: 700, apply: p => top.style.setProperty('--qrzw', (p || 340) + 'px') });
  qrzSplit.classList.add('qrzsplit');
  // il bordo in basso (senza waterfall) serve se c'è almeno un riquadro accanto
  const grip = () => { if (map || qrz) { if (!mapGrip.isConnected) top.append(mapGrip); } else mapGrip.remove(); };
  function showQrz(on) {
    if (qrz) { max.drop(qrz.el); qrzSplit.remove(); qrz.close(); qrz.el.remove(); qrz = null; }
    if (on) { qrz = rxQrz(); qrz.el.querySelector('header').append(max.button(qrz.el)); top.append(qrzSplit, qrz.el); }
    qrzBtn.classList.toggle('active', on); top.classList.toggle('withqrz', on); grip();
  }
  const max = maximizer(view, () => bar.offsetTop + bar.offsetHeight, el => { wf.fill(el === wf.el ? view.clientHeight - bar.offsetTop - bar.offsetHeight : 0); if (el !== wf.el) wf.size(); });
  wf.el.append(max.button(wf.el));
  function showMap(on) { if (map) { max.drop(map.el); mapSplit.remove(); map.close(); map.el.remove(); map = null; } if (on) { map = rxMap(); map.el.append(max.button(map.el)); top.append(mapSplit, map.el); } mapBtn.classList.toggle('active', on); top.classList.toggle('withmap', on); grip(); }
  // anche il waterfall: senza, gli avvisi vanno in una riga a parte
  const WFKEY = 'dxstation.rxwf.on';
  const wfBtn = h('button', { class: 'small', title: 'Mostra o nasconde il waterfall', onclick: () => { const on = wf.el.classList.contains('hidden'); try { localStorage.setItem(WFKEY, on ? '1' : '0'); } catch { } showWf(on); } }, 'Waterfall');
  function showWf(on) { if (!on && max.is(wf.el)) max.off(); wf.el.classList.toggle('hidden', !on); top.classList.toggle('nowf', !on); wfBtn.classList.toggle('active', on); if (on) { wf.el.append(note); wf.size(); } else top.before(note); }
  // una barra sola: ricezione e ingresso audio, frequenza, radio (modello, modo, strumenti), ora e finestre; se non ci sta va a capo
  // i messaggi dell'ultimo intervallo vanno nella barra del turno, a destra: nella barra in alto non c'è posto
  info.className = 'rxinfo'; bar.append(info);
  view.append(h('div', { class: 'rxhero' }, run, dev, chan, modes, band, meter, level, h('span', { class: 'rxsep' }), lamp, dial, h('span', { class: 'muted' }, 'MHz'), rig, clock, per, wfBtn, mapBtn, qrzBtn),
    bar, top,
    cols);
  // bordi fra le finestre: colonne, e altezza di «Frequenza RX» (la pagina scorre se serve più posto)
  const fit = () => { const f = rx.el.classList.contains('fixed'); cols.style.minHeight = f ? rx.el.offsetHeight + panel.el.offsetHeight + 8 + 'px' : ''; };
  side.append(rx.el, splitter('rxh', { before: () => rx.el, min: 70, apply: p => { rx.el.classList.toggle('fixed', !!p); rx.el.style.height = p ? p + 'px' : ''; fit(); } }), panel.el);
  const fitRo = new ResizeObserver(fit); fitRo.observe(panel.el);
  cols.append(act, splitter('cols', { vertical: true, before: () => act, after: () => side, min: 330, minAfter: 430, apply: r => cols.style.setProperty('--actw', (r || 1.25) + 'fr') }), side);
  for (const el of [act, rx.el]) { const hd = el.querySelector('header'); hd.append(max.button(el)); hd.addEventListener('dblclick', () => hd.querySelector('.maxbtn').click()); }
  const closeList = decodes(list); showMap(localStorage.getItem(MAPKEY) !== '0'); showQrz(localStorage.getItem(QRZKEY) === '1'); showWf(localStorage.getItem(WFKEY) !== '0');

  async function loadDevices() {
    const r = await call('rx.devices').catch(e => ({ devices: [], error: e.message }));
    if (disposed) return;
    const inp = r.devices.filter(d => !d.output), out = r.devices.filter(d => d.output);
    const grp = (label, items, pre) => items.length ? h('optgroup', { label }, items.map(d => h('option', { value: d.id }, pre + d.name))) : null;
    dev.replaceChildren(...[h('option', { value: '' }, inp.length ? 'Ingresso predefinito di Windows' : 'Nessun ingresso audio collegato'),
      grp('Ingressi', inp, ''), grp('Audio riprodotto dal PC', out, '🔊 ')].filter(Boolean));
    if (st && st.device && !r.devices.some(d => d.id === st.device)) dev.append(h('option', { value: st.device }, 'Dispositivo scelto (non collegato)'));
    if (st) dev.value = st.device;
    if (r.error) toast(r.error, 'error');
  }

  // solo le frequenze permesse nella regione scelta
  const freqs = () => Object.fromEntries(Object.entries(FREQS[st.mode]).filter(([b, f]) => { const l = (S.limits || {})[b]; return !S.limits || (l && f >= l[0] && f <= l[1]); }));
  function drawRig() {
    const r = S.rig || {}; rig.classList.toggle('hidden', !r.enabled); if (!r.enabled) return;
    const bar = (name, p, txt, bad) => h('span', { class: 'g' }, h('span', { class: 'muted' }, name), h('div', { class: 'meter' }, h('i', { class: bad ? 'bad' : '', style: `width:${Math.max(0, Math.min(100, p * 100))}%` })), h('span', { class: 'mono' }, txt));
    rig.replaceChildren(...[h('b', null, r.connected ? r.model : 'Radio non collegata'), !r.connected && r.error ? h('span', { class: 'muted' }, r.error) : null,
      r.connected ? h('span', { class: 'mono', title: `${r.freq.toFixed(6)} MHz` }, `${rigMode(r.mode)}${r.split ? ' · split' : ''}`) : null, // la frequenza è già a sinistra
      r.connected && S.settings.rig.mode === 'data' && r.mode && !['PKTUSB', 'DATA'].includes(r.mode) ? h('button', { class: 'small', title: 'Per FT8, FT4 e FT2 la radio va in DATA-U', onclick: () => set({ dial: st.dial }) }, 'Metti in DATA-U') : null,
      r.s != null ? bar('S', (r.s + 54) / 114, r.s >= 0 ? `S9${r.s > 0 ? '+' + Math.round(r.s) : ''}` : `S${Math.max(0, Math.round(9 + r.s / 6))}`) : null,
      r.watt != null ? bar('Potenza', r.watt / 100, `${Math.round(r.watt)} W`) : null, r.swr != null ? bar('ROS', (r.swr - 1) / 3, r.swr.toFixed(1), r.swr > 2.5) : null, r.alc != null ? bar('ALC', r.alc, `${Math.round(r.alc * 100)}%`, r.alc > 0.5) : null].filter(Boolean));
  }
  function bandOptions() {
    const f = freqs();
    band.replaceChildren(h('option', { value: '' }, 'Altra frequenza'), ...Object.keys(f).map(b => h('option', { value: b }, b)));
    const k = Object.keys(f).find(b => Math.abs(f[b] - st.dial) < 0.0006);
    band.value = k || '';
  }

  function drawMark() {
    if (!st || !S.tx) return;
    wf.marks({ tx: S.tx.freq, rx: S.tx.rxFreq, bw: st.mode === 'FT8' ? 50 : st.mode === 'FT4' ? 83 : 167, on: S.tx.on }); wf.slot(st.slot);
    const p = S.tx.armed ? S.tx.parity : S.tx.settings.parity, sl = st.slot;
    per.textContent = 'TX ' + (sl === 15 ? (p ? '15/45' : '00/30') : p ? 'dispari' : 'pari'); lamp.className = 'lamp' + (S.tx.on ? ' tx' : st.running ? ' rx' : '');
  }
  function draw() {
    if (!st || disposed) return;
    drawMark();
    run.textContent = st.running ? 'Ferma la ricezione' : 'Avvia la ricezione';
    run.classList.toggle('primary', !st.running);
    for (const b of modes.children) b.classList.toggle('active', b.dataset.mode === st.mode);
    chan.value = st.channel;
    if (document.activeElement !== dial) dial.value = Number(st.dial).toFixed(4).replace(/0$/, '');
    bandOptions();
    const p = st.running ? Math.max(0, Math.min(1, (st.level + 80) / 80)) : 0, m = meter.firstChild;
    m.style.width = p * 100 + '%'; m.className = st.clip ? 'bad' : st.level < -65 ? 'low' : '';
    level.textContent = st.running ? `${Math.round(st.level)} dB` : '';
    note.textContent = !st.running ? (st.error || (st.listen ? 'È attivo l\'ascolto della pagina Radio: avviando questa ricezione si ferma.' : '') || 'Scegli l\'ingresso audio della radio, il modo e la banda, poi premi «Avvia la ricezione».')
      : !st.audio ? 'La scheda audio non sta inviando segnale' : st.clip ? 'Segnale troppo forte: abbassa il livello audio' : '';
    note.classList.toggle('hidden', !note.textContent);
    note.classList.toggle('small', st.running && st.audio);
    const own = store.decodes.filter(d => d.mode === st.mode).slice(-60).map(d => d.dt).sort((a, b) => a - b);
    const med = own.length >= 5 ? own[own.length >> 1] : null;
    info.textContent = !st.running ? '' : med !== null && Math.abs(med) > 1 ? `Orologio del PC fuori di ${med > 0 ? '+' : ''}${med.toFixed(1)} s: sincronizza l'ora di Windows`
      : st.lastMs ? `${st.lastCount} messaggi nell'ultimo intervallo · ${(st.lastMs / 1000).toFixed(1)} s` : 'In attesa del primo intervallo completo…';
  }

  async function set(a) { try { st = await call('rx.set', a); draw(); } catch (e) { toast(e.message, 'error', 7000); st = await call('rx.status'); draw(); } }
  function changeMode(m) {
    // stessa banda, frequenza abituale del nuovo modo
    const b = st.band, f = FREQS[m][b], onStd = Object.values(FREQS[st.mode]).some(x => Math.abs(x - st.dial) < 0.0006);
    set(onStd && f ? { mode: m, dial: f } : { mode: m });
  }
  async function toggle() {
    run.disabled = true;
    try {
      // dopo l'ascolto dalla pagina Radio si torna alla frequenza abituale della banda, non dove si ascoltava la fonia
      const f = FREQS[st.mode][st.band]; if (!st.running && st.listen && f && Math.abs(f - st.dial) > 0.0006) await call('rx.set', { dial: f });
      st = await call(st.running ? 'rx.stop' : 'rx.start');
    } catch (e) { toast(e.message, 'error', 7000); }
    run.disabled = false; draw();
  }

  function line(d) {
    if (!st) return; const raw = atob(d), b = new Uint8Array(raw.length); for (let k = 0; k < b.length; k++) b[k] = raw.charCodeAt(k);
    if (!S.tx || !S.tx.on) { for (let k = 0; k < bins; k++) avg[k] += (b[k] - avg[k]) * 0.008; avgN++; }
    wf.push(b, Date.now());
  }
  const tick = setInterval(() => {
    if (!st) return; const s = st.slot * 1000, p = st.running ? (Date.now() % s) / s * 100 : 0; prog.style.width = p + '%'; clock.textContent = new Date().toISOString().slice(11, 19);
    ptext.textContent = !st.running ? '' : s === 15000 ? `${Math.floor((Date.now() % s) / 1000)}/15` : `${((Date.now() % s) / 1000).toFixed(1)}/${st.slot}`;
  }, 100);

  const offs = [on('rx.line', line),
    on('decode', wf.label), on('tx', drawMark), on('rx', r => { st = r; draw(); }), on('listen', async () => { st = await call('rx.status').catch(() => st); draw(); }), on('rig', async () => { drawRig(); st = await call('rx.status').catch(() => st); draw(); })];
  document.addEventListener('tx-changed', drawMark);
  const poll = setInterval(async () => { if (st && st.running) { st = await call('rx.status').catch(() => st); draw(); } }, 1000);
  drawRig();
  call('rx.status').then(r => { st = r; bins = r.bins; maxHz = r.maxHz; wf.format(bins, maxHz); draw(); loadDevices(); }).catch(e => toast(e.message, 'error'));
  // la chiamata automatica vale solo con questa pagina aperta, sotto gli occhi dell'operatore
  return () => { if ((S.tx && S.tx.autoCall || {}).on) call('auto.set', { on: false }).then(r => { S.tx = r; }).catch(() => { }); disposed = true; clearInterval(tick); clearInterval(poll); clearInterval(kpTimer); showMap(false); showQrz(false); max.close(); fitRo.disconnect(); wf.close(); offs.forEach(f => f()); document.removeEventListener('tx-changed', drawMark); panel.close(); rx.close(); closeList(); };
}
