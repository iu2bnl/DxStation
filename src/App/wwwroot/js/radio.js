import { S, store, call, on, h, toast, select, bandOf, rigMode, nav, confirmDialog } from './core.js';
import { needle, scope, spotLabels } from './lcd.js';
import entry from './entry.js';
import { quad } from './quad.js';
import { contestBar } from './contestbar.js';

const MODES = [['LSB', 'LSB'], ['USB', 'USB'], ['CW', 'CW-U'], ['CWR', 'CW-L'], ['PKTUSB', 'DATA-U'], ['PKTLSB', 'DATA-L'], ['RTTY', 'RTTY-L'], ['RTTYR', 'RTTY-U'], ['AM', 'AM'], ['AMN', 'AM-N'], ['FM', 'FM'], ['FMN', 'FM-N'], ['PKTFM', 'DATA-FM']];
const BANDS = ['160m', '80m', '60m', '40m', '30m', '20m', '17m', '15m', '12m', '10m', '6m'];
const W_SSB = [0, 300, 400, 600, 850, 1100, 1200, 1500, 1650, 1800, 1950, 2100, 2200, 2300, 2400, 2500, 2600, 2700, 2800, 2900, 3000, 3200, 3500, 4000];
const W_CW = [0, 50, 100, 150, 200, 250, 300, 350, 400, 450, 500, 600, 800, 1200, 1400, 1700, 2000, 2400, 3000, 3200, 3500, 4000];
const SPANS = ['1 kHz', '2 kHz', '5 kHz', '10 kHz', '20 kHz', '50 kHz', '100 kHz', '200 kHz', '500 kHz', '1 MHz'];
const SCOPES = ['3DSS · centro', '3DSS · cursore', '3DSS · fisso', 'Waterfall · centro', 'Waterfall · centro, medio', 'Waterfall · centro, piccolo', 'Waterfall · cursore', 'Waterfall · cursore, medio', 'Waterfall · cursore, piccolo', 'Waterfall · fisso', 'Waterfall · fisso, medio', 'Waterfall · fisso, piccolo'];
// la FT-710 non distingue le grandezze del waterfall e accetta solo questi codici
const SCOPES710 = { 0: SCOPES[0], 1: SCOPES[1], 2: SCOPES[2], 4: 'Waterfall · centro', 7: 'Waterfall · cursore', 10: 'Waterfall · fisso' };
const METERS = ['PO', 'COMP', 'ALC', 'VDD', 'ID', 'SWR'], SPEEDS = ['Lenta 1', 'Lenta 2', 'Veloce 1', 'Veloce 2', 'Veloce 3'];
const POS = ['CENTER', 'CURSOR', 'FIX'], SPD = ['SLOW1', 'SLOW2', 'FAST1', 'FAST2', 'FAST3'];
// scMode della radio: 0-2 3DSS, poi waterfall per posizione e grandezza
const parts = m => m < 3 ? [true, m, 0] : [false, Math.floor((m - 3) / 3), (m - 3) % 3];
// frequenze abituali (MHz) dei modi digitali, per il pulsante AUTO
const FT8 = { '160m': 1.840, '80m': 3.573, '60m': 5.357, '40m': 7.074, '30m': 10.136, '20m': 14.074, '17m': 18.100, '15m': 21.074, '12m': 24.915, '10m': 28.074, '6m': 50.313 };
const JS8 = { '160m': 1.842, '80m': 3.578, '40m': 7.078, '30m': 10.130, '20m': 14.078, '17m': 18.104, '15m': 21.078, '12m': 24.922, '10m': 28.078, '6m': 50.318 };
const CWEND = { '160m': 1.838, '80m': 3.570, '40m': 7.040, '30m': 10.130, '20m': 14.070, '17m': 18.095, '15m': 21.070, '12m': 24.915, '10m': 28.070, '6m': 50.100 };
/** Modo abituale per una frequenza. */
const autoMode = f => { const b = bandOf(f), near = t => t[b] && f >= t[b] - .0005 && f <= t[b] + .003; return near(FT8) || near(JS8) ? 'PKTUSB' : CWEND[b] && f < CWEND[b] ? 'CW' : b !== '60m' && f < 10 ? 'LSB' : 'USB'; };
const STEPS = [1, 10, 100, 500, 1000, 2500, 5000, 10000];
// frequenze di partenza (MHz) della scelta di banda in SSB e in CW; poi vale l'ultima usata su quella banda
const SSBF = { '160m': 1.850, '80m': 3.700, '60m': 5.3605, '40m': 7.150, '20m': 14.200, '17m': 18.140, '15m': 21.250, '12m': 24.950, '10m': 28.500, '6m': 50.150 };
// RTTY: frequenza della radio (in RTTY-L con FSK, oppure in DATA-U con la scheda audio)
const RTTYF = { '160m': 1.838, '80m': 3.584, '40m': 7.040, '30m': 10.145, '20m': 14.090, '17m': 18.105, '15m': 21.085, '12m': 24.925, '10m': 28.085, '6m': 50.600 };
// SSTV: frequenze di chiamata; sotto i 10 MHz in LSB, come la fonia
const SSTVF = { '160m': 1.890, '80m': 3.735, '40m': 7.043, '30m': 10.132, '20m': 14.230, '15m': 21.340, '12m': 24.975, '10m': 28.680 };
const CWF = { '160m': 1.830, '80m': 3.530, '60m': 5.3545, '40m': 7.025, '30m': 10.115, '20m': 14.030, '17m': 18.080, '15m': 21.030, '12m': 24.900, '10m': 28.030, '6m': 50.090 };
const kindOf = m => ['CW', 'CWR'].includes(m) ? 'CW' : ['LSB', 'USB'].includes(m) ? 'SSB' : '';
const KEY = 'dxstation.radio4';
const opt = Object.assign({ order: [], shut: ['mem', 'filter', 'scope', 'clar', 'tx', 'cw'], step: 100, video: '' }, (() => { try { return JSON.parse(localStorage.getItem(KEY)) || {}; } catch { return {}; } })());
const keep = () => { try { localStorage.setItem(KEY, JSON.stringify(opt)); } catch { } };
const dots = mhz => { const s = String(Math.round(mhz * 1e6)).padStart(7, '0'); return [s.slice(0, -6), s.slice(-6, -3), s.slice(-3)]; };
const sUnits = s => s >= 0 ? `S9${s > 0 ? '+' + Math.round(s) : ''}` : `S${Math.max(0, Math.round(9 + s / 6))}`;

/** Comando della radio dal PC: ogni valore mostrato è quello riletto dalla radio. */
export default function (view, _params, addon, kind = {}) {
  view.classList.add('radiopage');
  let st = null, disposed = false, busy = 0, rig = S.rig || {};
  const updates = [], v = id => st && st.values ? st.values[id] : undefined;

  // ---------- comandi ----------
  async function run(cmd, a) {
    busy++;
    try { const r = await call(cmd, a); if (r && r.rig) { st = r; rig = r.rig; } return r; }
    catch (e) { toast(e.message, 'error', 6000); }
    finally { busy--; draw(); }
  }
  const pending = {}; // mentre si trascina un cursore parte solo l'ultimo valore
  async function set(id, value) {
    if (pending[id]) { pending[id].next = value; return; }
    const p = pending[id] = { next: value };
    while (p.next != null && !disposed) {
      const x = p.next; p.next = null;
      try { const got = await call('rig.set', { id, value: x }); if (st) st.values[id] = got; } catch (e) { toast(e.message, 'error', 6000); p.next = null; }
    }
    delete pending[id]; draw();
  }
  const editing = el => document.activeElement === el && el.tagName === 'INPUT' && el.type !== 'range';
  const usable = id => v(id) != null;
  const mark = (el, id) => { const no = st && st.full && id in st.values && st.values[id] == null; el.classList.toggle('na', !!no); el.title = no ? 'La radio non accetta questo comando, almeno nel modo attuale' : ''; };
  const row = (label, ...kids) => h('div', { class: 'ctl' }, h('span', { class: 'lab' }, label), ...kids);
  const two = (...x) => h('div', { class: 'two' }, x);

  function toggle(id, label) {
    const b = h('input', { type: 'checkbox', onchange: () => set(id, b.checked ? 1 : 0) }), el = h('label', { class: 'ctl tog' }, h('span', { class: 'lab' }, label), b);
    updates.push(() => { mark(el, id); b.disabled = !usable(id); if (!pending[id]) b.checked = !!v(id); });
    return el;
  }
  function pick(id, label, names) {
    const s = select(names.map((n, i) => [String(i), n]), '', { onchange: () => set(id, +s.value) }), el = row(label, s); let m710 = false;
    updates.push(() => {
      if (id === 'scMode' && !m710 && rig.model === 'FT-710') { m710 = true; s.replaceChildren(...Object.entries(SCOPES710).map(([k, n]) => h('option', { value: k }, n))); }
      mark(el, id); s.disabled = !usable(id); if (!pending[id]) s.value = String(v(id) ?? '');
    });
    return el;
  }
  function slider(id, label, fmt = x => x, scale) {
    const r = h('input', { type: 'range', oninput: () => { out.textContent = fmt(+r.value); set(id, +r.value); } }), out = h('b'), el = h('div', { class: 'ctl' }, h('span', { class: 'lab' }, label, ' ', out), r); let ready = false;
    updates.push(() => {
      const g = st && st.ranges[id]; if (g && !ready) { [r.min, r.max, r.step] = scale || g; ready = true; }
      mark(el, id); r.disabled = !usable(id); if (usable(id) && !pending[id]) { r.value = v(id); out.textContent = fmt(v(id)); } else if (!usable(id)) out.textContent = '—';
    });
    return el;
  }

  // ---------- pannelli: si chiudono e si spostano, e la disposizione resta ----------
  const panels = {};
  let extra = null; // etichetta accanto al titolo del pannello che si sta creando
  function panel(id, title, ...kids) {
    const body = h('div', { class: 'pbody' }, ...kids), chev = h('button', { class: 'chev', title: 'Apre o chiude il pannello', onclick: () => { opt.shut = opt.shut.includes(id) ? opt.shut.filter(x => x !== id) : [...opt.shut, id]; keep(); shut(); } });
    const el = h('section', { class: 'rpanel', 'data-id': id }, h('header', null, h('b', null, title), extra || null, h('span', { class: 'grip', title: 'Trascina per spostare il pannello' }, '⠿'), chev), body);
    const shut = () => { const c = opt.shut.includes(id); el.classList.toggle('shut', c); chev.textContent = c ? '❯' : '⌄'; }; shut();
    const head = el.firstChild; head.draggable = true;
    head.addEventListener('dragstart', e => { e.dataTransfer.setData('text/plain', id); e.dataTransfer.effectAllowed = 'move'; el.classList.add('drag'); });
    head.addEventListener('dragend', () => el.classList.remove('drag'));
    el.addEventListener('dragover', e => e.preventDefault());
    el.addEventListener('drop', e => {
      e.preventDefault(); const from = panels[e.dataTransfer.getData('text/plain')]; if (!from || from === el) return;
      const r = el.getBoundingClientRect(); el.parentNode.insertBefore(from, e.clientY < r.top + r.height / 2 ? el : el.nextSibling);
      opt.order = cols.map(c => [...c.children].map(x => x.dataset.id).filter(Boolean)); keep();
    });
    return panels[id] = el;
  }

  // ---------- frequenza ----------
  async function tune(mhz, vfo) {
    if (!(mhz > 0.02 && mhz < 500)) { toast('Frequenza non valida', 'warn'); return; }
    if (st && st.full && vfo) await run('rig.vfoFreq', { vfo, mhz }); else { await run('rig.setFreq', { mhz }); refresh(); }
  }
  let want = 0, sending = false; // rotella e sintonia elastica: si sommano e parte solo l'ultima
  async function nudge(hz) {
    if (!rig.connected) return;
    want = Math.max(0.03, (want || rig.freq) + hz / 1e6); drawFreq(want); if (sending) return; sending = true;
    try { while (want && !disposed) { const f = want; await call('rig.setFreq', { mhz: Math.round(f * 1e6) / 1e6 }); rig.freq = f; if (want === f) want = 0; } }
    catch (e) { want = 0; stopElastic(); toast(e.message, 'error', 6000); }
    sending = false; refresh();
  }
  const big = h('div', { class: 'bigfreq mono', title: 'Rotella del mouse sopra una cifra: la cambia. Clic nella metà alta: su, in quella bassa: giù' });
  let shown = '';
  function drawFreq(f) {
    const s = f > 0 ? dots(f).join('.') : '--.---.---'; if (s === shown) return; shown = s;
    let p = s.replace(/\./g, '').length; big.replaceChildren(...[...s].map(c => c === '.' ? h('i', null, '.') : h('span', { 'data-p': --p }, c)));
  }
  const digit = e => e.target.dataset && e.target.dataset.p != null ? 10 ** +e.target.dataset.p : 0;
  big.addEventListener('wheel', e => { e.preventDefault(); nudge((digit(e) || opt.step) * (e.deltaY < 0 ? 1 : -1)); }, { passive: false });
  big.addEventListener('click', e => { const d = digit(e); if (d) { const r = e.target.getBoundingClientRect(); nudge(e.clientY < r.top + r.height / 2 ? d : -d); } });

  const freqIn = (vfo, get) => {
    const i = h('input', { class: 'mono', title: 'Frequenza in MHz, poi Invio', onkeydown: e => { if (e.key === 'Enter') i.blur(); }, onchange: () => { const f = parseFloat(i.value.replace(',', '.')); tune(f, vfo); } });
    updates.push(() => { i.disabled = !rig.connected; if (!editing(i)) i.value = get() > 0 ? get().toFixed(6) : ''; }); return i;
  };
  const stepSel = select(STEPS.map(s => [String(s), s >= 1000 ? s / 1000 + ' kHz' : s + ' Hz']), String(opt.step), { title: 'Passo di sintonia', onchange: () => { opt.step = +stepSel.value; keep(); } });
  // sintonia elastica: più si tira, più corre; al rilascio si ferma
  const elState = h('b', { class: 'elstate' }, 'Ferma');
  const el = h('input', { type: 'range', min: '-100', max: '100', value: '0', class: 'elastic' }); let elTimer = 0, elAcc = 0;
  const stopElastic = () => { clearInterval(elTimer); elTimer = 0; elAcc = 0; el.value = 0; elState.textContent = 'Ferma'; };
  el.addEventListener('input', () => { if (!elTimer) elTimer = setInterval(() => {
    const x = +el.value / 100; elState.textContent = Math.abs(x) < .04 ? 'Ferma' : x > 0 ? 'Su ▲' : 'Giù ▼'; if (Math.abs(x) < .04) return; elAcc += Math.sign(x) * 10 ** (1 + Math.abs(x) * 3.7) * .1; // da una decina di Hz a circa 50 kHz al secondo
    const hz = Math.trunc(elAcc / 10) * 10; if (hz) { elAcc -= hz; nudge(hz); }
  }, 100); });
  for (const ev of ['pointerup', 'pointercancel', 'change', 'blur']) el.addEventListener(ev, stopElastic);

  const bandBtns = BANDS.map(b => h('button', { onclick: () => run('rig.band', { band: b }) }, b.replace('m', '')));
  updates.push(() => bandBtns.forEach((b, i) => { b.disabled = !st || !st.full || !rig.connected; b.classList.toggle('active', bandOf(rig.freq) === BANDS[i]); }));

  // ---------- display ----------
  const hand = needle(), sc = scope(), txt = (c, t = '') => h('span', { class: c }, t);
  const rxMode = txt('tag org'), txMode = txt('tag org'), txF = txt('txf'), power = txt('rfp', 'RF POWER'), rxF = txt('rxf'), tuneL = txt('ltune'), scopeL = txt('lscope');
  const cell = (name, id, f, next) => {
    const b = h('b'), e = h('button', { class: 'cell', onclick: () => usable(id) && set(id, next(v(id))) }, h('small', null, name), b);
    updates.push(() => { mark(e, id); if (!e.classList.contains('na')) e.title = 'Clic per cambiare'; e.disabled = !usable(id); b.textContent = usable(id) ? f(v(id)) : '—'; }); return e;
  };
  const cells = h('div', { class: 'cells' }, cell('ATT', 'att', a => a ? a * 6 + 'dB' : 'OFF', a => (a + 1) % 4), cell('IPO', 'preamp', a => ['IPO', 'AMP1', 'AMP2'][a], a => (a + 1) % 3), cell('DNF', 'dnf', a => a ? 'ON' : 'OFF', a => a ? 0 : 1), cell('AGC', 'agc', a => ['OFF', 'FAST', 'MID', 'SLOW', 'AUTO'][a], a => a % 4 + 1), h('div', { class: 'fbox' }, sc.filter));
  // ascolto di questa pagina, separato dalla ricezione FT8: uno spegne l'altro
  let lst = null; const rxText = h('span'), rxNote = h('span', { class: 'muted rxnote' });
  const listen = async on => { rxBtn.disabled = goBtn.disabled = true; try { wfFormat(await call('rx.listen', { on })); } catch (e) { toast(e.message, 'error', 7000); } rxBtn.disabled = goBtn.disabled = false; };
  const rxBtn = h('button', { class: 'small', onclick: () => listen(!(lst && lst.running)) }), goBtn = h('button', { class: 'small', onclick: () => listen(true) }, 'Avvia la ricezione'), wfNote = h('div', { class: 'schint' }, rxText, goBtn);
  // stazioni SSB e CW dal cluster: clic per andarci e preparare il QSO
  const pickSpot = s => { run('rig.recall', { mhz: s.freq / 1000, mode: s.mode === 'CW' ? 'CW' : bandOf(s.freq / 1000) !== '60m' && s.freq < 10000 ? 'LSB' : 'USB' }).then(refresh); qso.pick(s.call); };
  const lab = spotLabels({ modes: kind.spots || ['SSB', 'CW'], span: opt.wspan || 5, onSpan: x => { opt.wspan = x; keep(); draw(); }, onPick: pickSpot }); // ± 5 kHz: come lo scope della radio a 10 kHz
  const lcd = h('div', { class: 'lcd' }, h('div', { class: 'ltop' }, hand.el, h('div', { class: 'lbadge' }, txt('tag grn', 'RX'), rxMode), rxF, h('div', { class: 'ltx' }, h('div', { class: 'lbadge' }, txt('tag red', 'TX'), txMode), txF, power)),
    cells, h('div', { class: 'lline' }, tuneL, scopeL), lab.strip, h('div', { class: 'scwrap' }, sc.el, txt('sclab', 'Audio del ricevitore'), lab.over, wfNote));
  const wfFormat = r => {
    lst = r; sc.format(r.bins, r.maxHz); sc.set({ live: r.running }); wfNote.classList.toggle('hidden', r.running); rxBtn.textContent = r.running ? 'Ferma la ricezione' : 'Avvia la ricezione'; rxBtn.classList.toggle('on', r.running);
    rxText.textContent = r.error || (r.ft8 ? 'È accesa la ricezione FT8-FT4-FT2: avviando questa si ferma.' : 'Avvia la ricezione per vedere spettro e waterfall dell\'audio.');
    rxNote.textContent = r.running && !r.audio ? 'La scheda audio non sta inviando segnale' : '';
  };
  const line = d => { const raw = atob(d), b = new Uint8Array(raw.length); for (let k = 0; k < b.length; k++) b[k] = raw.charCodeAt(k); sc.push(b); };

  // schermo vero della radio: uscita video della FT-710 collegata a un acquisitore HDMI/USB
  const video = h('video', { class: 'rvideo hidden', autoplay: true, muted: true, playsinline: true }); let stream = null;
  const vsel = h('select', { title: 'Acquisitore video', onchange: () => startVideo(vsel.value) }), vbtn = h('button', { class: 'small', onclick: () => stream ? stopVideo(true) : startVideo(opt.video) });
  const vhelp = h('div', { class: 'muted vhelp' }, 'Per vedere lo schermo vero della radio collega la sua uscita video a un acquisitore HDMI/USB, poi premi il pulsante. Via CAT lo schermo non si può leggere.');
  function drawVideo() { video.classList.toggle('hidden', !stream); lcd.classList.toggle('hidden', !!stream); vsel.classList.toggle('hidden', !stream); vbtn.textContent = stream ? 'Torna al display del programma' : 'Mostra lo schermo della radio'; }
  function dropStream() { if (stream) for (const x of stream.getTracks()) x.stop(); stream = null; video.srcObject = null; }
  function stopVideo(forget) { dropStream(); if (forget) { opt.video = ''; keep(); } drawVideo(); }
  async function startVideo(id, quiet) {
    try {
      if (!navigator.mediaDevices) throw new Error('Acquisizione video non disponibile');
      const s = await navigator.mediaDevices.getUserMedia({ audio: false, video: { deviceId: id ? { exact: id } : undefined, width: { ideal: 1280 }, height: { ideal: 720 } } });
      if (disposed) { for (const x of s.getTracks()) x.stop(); return; }
      dropStream(); stream = s; video.srcObject = s; s.getVideoTracks()[0].addEventListener('ended', () => { if (stream === s) stopVideo(false); });
      const cams = (await navigator.mediaDevices.enumerateDevices()).filter(d => d.kind === 'videoinput'), cur = s.getVideoTracks()[0].getSettings().deviceId;
      vsel.replaceChildren(...cams.map(d => h('option', { value: d.deviceId }, d.label || 'Video'))); vsel.value = cur; opt.video = cur; keep();
    } catch (e) { if (!quiet) toast(e.name === 'NotFoundError' || e.name === 'OverconstrainedError' ? 'Nessun acquisitore video collegato' : e.name === 'NotAllowedError' ? 'Windows non permette l\'accesso al video: controlla Privacy e sicurezza → Fotocamera' : e.name === 'NotReadableError' ? 'L\'acquisitore video è usato da un altro programma' : e.message, 'error', 7000); }
    drawVideo();
  }

  // ---------- trasmissione: solo finché si tiene premuto ----------
  let moxTimer = 0, moxDown = false;
  const ptt = h('button', { class: 'ptt', title: 'Tieni premuto per trasmettere' }, 'PTT');
  const pttOff = () => { if (!moxDown) return; moxDown = false; clearInterval(moxTimer); ptt.classList.remove('active'); call('rig.mox', { on: false }).catch(e => toast(e.message, 'error', 8000)); };
  const pttOn = async () => {
    if (moxDown) return; moxDown = true; ptt.classList.add('active');
    try { await call('rig.mox', { on: true }); if (!moxDown) { call('rig.mox', { on: false }).catch(() => {}); return; } moxTimer = setInterval(() => call('rig.mox', { keep: true }).catch(e => { pttOff(); toast(e.message, 'error', 6000); }), 400); }
    catch (e) { moxDown = false; ptt.classList.remove('active'); toast(e.message, 'error', 6000); }
  };
  ptt.addEventListener('pointerdown', e => { if (e.button) return; ptt.setPointerCapture(e.pointerId); pttOn(); });
  for (const ev of ['pointerup', 'pointercancel', 'lostpointercapture']) ptt.addEventListener(ev, pttOff); addEventListener('blur', pttOff);
  const tuneBtn = h('button', { title: 'La radio trasmette per qualche secondo', onclick: () => run('rig.tuner') }, 'Accorda');

  // ---------- testata ----------
  const dot = h('span', { class: 'catdot' }), model = h('h1');
  // scelta di banda e modo, come nella scheda FT8-FT4-FT2: si torna all'ultima frequenza usata lì
  opt.mem = opt.mem && typeof opt.mem === 'object' ? opt.mem : {};
  async function goBand(b, k) {
    if (!rig.connected) { toast('La radio non è collegata', 'warn'); return; }
    if (!BANDS.includes(b)) b = '20m';
    if (k === 'SSB' && !SSBF[b]) { toast(`In ${b} la fonia non è permessa: la radio va in CW`, 'warn', 6000); k = 'CW'; }
    if (k === 'RTTY' && !RTTYF[b]) { toast(`In ${b} non c'è un segmento RTTY`, 'warn', 6000); return; }
    if (k === 'SSTV' && !SSTVF[b]) { toast(`In ${b} non c'è una frequenza SSTV`, 'warn', 6000); return; }
    const f = opt.mem[b + ':' + k] || (k === 'CW' ? CWF : k === 'RTTY' ? RTTYF : k === 'SSTV' ? SSTVF : SSBF)[b];
    await run('rig.recall', { mhz: f, mode: k === 'CW' ? 'CW' : k === 'RTTY' ? ((S.settings.rtty || {}).rig === 'data' ? 'PKTUSB' : 'RTTY') : b !== '60m' && f < 10 ? 'LSB' : 'USB' }); refresh();
  }
  const bandSel = select([['', '—'], ...BANDS.map(b => [b, b])], '', { title: 'Banda', onchange: () => bandSel.value && goBand(bandSel.value, kind.mode || kindOf(rig.mode) || 'SSB') });
  // nella scheda SSB-CW-RTTY i tre pulsanti scelgono anche il riquadro: passando da o verso l'RTTY la pagina si ricostruisce
  const go = k => kind.pick && (k === 'RTTY') !== (kind.mode === 'RTTY') ? kind.pick(k === 'RTTY' ? 'RTTY' : 'SSB', k) : goBand(bandOf(rig.freq) || bandSel.value, k);
  const ssbB = h('button', { title: 'Fonia: LSB sotto i 10 MHz, USB sopra', onclick: () => go('SSB') }, 'SSB');
  const cwB = h('button', { title: 'CW', onclick: () => go('CW') }, 'CW');
  const rttyB = h('button', { title: 'RTTY: la radio va in RTTY-L (o DATA-U, se scelto in ☰ del riquadro RTTY)', onclick: () => go('RTTY') }, 'RTTY');
  const bandBar = h('div', { class: 'sbands' }, bandSel, ...kind.pick ? [ssbB, cwB, rttyB] : kind.mode ? [] : [ssbB, cwB]);
  // la frequenza si ricorda solo se la radio è nel modo giusto per la scheda (non la frequenza FT8 in DATA-U da cui si arriva)
  const modeFits = m => kind.mode === 'RTTY' ? ['RTTY', 'RTTYR'].includes(m) || ((S.settings.rtty || {}).rig === 'data' && ['PKTUSB', 'PKTLSB'].includes(m)) : kind.mode === 'SSTV' ? ['USB', 'LSB'].includes(m) : ['PKTUSB', 'PKTLSB', 'USB', 'LSB'].includes(m);
  updates.push(() => {
    const b = bandOf(rig.freq), k = kind.mode && modeFits(rig.mode) ? kind.mode : kind.mode ? '' : kindOf(rig.mode); for (const x of [bandSel, ssbB, cwB, rttyB]) x.disabled = !rig.connected;
    if (document.activeElement !== bandSel) bandSel.value = rig.connected && BANDS.includes(b) ? b : '';
    ssbB.classList.toggle('active', !!rig.connected && k === 'SSB'); cwB.classList.toggle('active', !!rig.connected && k === 'CW'); rttyB.classList.toggle('active', kind.mode === 'RTTY');
    if (rig.connected && BANDS.includes(b) && k && !want && !busy) { const key = b + ':' + k, f = Math.round(rig.freq * 1e6) / 1e6; if (opt.mem[key] !== f) { opt.mem[key] = f; keep(); } }
  });

  const offBtn = h('button', { class: 'off', onclick: async () => { const on = rig.connected; if (on && !await confirmDialog('Spegnere la radio?', 'Se è accesa anche la trasmissione, si ferma.', 'Spegni', true)) return; await run('rig.power', { on: !on }); refresh(); } });
  const head = h('div', { class: 'rhead' }, h('div', null, h('small', null, 'STAZIONE REMOTA'), model, addon ? bandBar : null), h('div', { class: 'rbtn' }, h('div', null,
    h('button', { title: 'Impostazioni', class: 'gear', onclick: () => nav('settings') }, '⚙'), offBtn), dot));
  const warn = h('div', { class: 'rwarn hidden' });

  // ---------- VFO ----------
  const vfoRow = (n, f, m) => {
    const i = freqIn(n, f), mode = h('span'), b = h('button', { onclick: () => run('rig.vfo', { op: n }) }, 'RX su ' + n), el = h('div', { class: 'vfo' }, h('div', null, h('b', null, 'VFO ' + n), mode), i, b);
    updates.push(() => { const rx = !!st && st.onB === (n === 'B'), tx = !!rig.split !== rx; mode.textContent = [rigMode(m()), [rx && 'RX', tx && 'TX'].filter(Boolean).join('+')].filter(Boolean).join(' · '); b.disabled = !rig.connected; el.classList.toggle('active', rx); }); return el;
  };
  const splitSel = select([['simplex', 'Stesso VFO'], ['split', 'Split']], 'simplex', { title: 'VFO usato per trasmettere', onchange: () => run('rig.vfo', { op: splitSel.value }) }), splitTxt = h('div', { class: 'lab' });
  updates.push(() => { splitSel.disabled = !rig.connected; splitSel.value = rig.split ? 'split' : 'simplex'; const b = st && st.onB, x = b ? 'B' : 'A', y = b ? 'A' : 'B'; splitSel.options[0].textContent = `Stesso VFO · ${x}`; splitSel.options[1].textContent = `Split · RX ${x} → TX ${y}`; splitTxt.textContent = rig.split ? `SPLIT ON · RX VFO ${x} · TX VFO ${y}` : `SPLIT OFF · VFO ${x}`; });
  const op = (o, text) => { const b = h('button', { onclick: () => run('rig.vfo', { op: o }) }, text); updates.push(() => { b.disabled = !rig.connected; }); return b; };

  // ---------- memorie ----------
  const memN = h('span', { class: 'pill' }, 'Da leggere'), mems = h('div', { class: 'mems' }, h('p', { class: 'muted' }, 'Leggi le memorie salvate nella radio, poi fai clic su una per sintonizzarla.'));
  const memBtn = h('button', { onclick: async () => {
    memBtn.disabled = true; memBtn.textContent = 'Lettura…'; const l = await run('rig.memories'); memBtn.disabled = false; memBtn.textContent = 'Leggi dalla radio'; if (!Array.isArray(l)) return; memN.textContent = l.length || 'Vuote';
    mems.replaceChildren(...l.length ? l.map(m => h('button', { class: 'mem', onclick: () => run('rig.recall', { mhz: m.mHz, mode: m.mode }) }, h('b', { class: 'mono' }, String(m.no).padStart(2, '0')), h('span', { class: 'mono freq' }, m.mHz.toFixed(4)), h('span', { class: 'muted' }, rigMode(m.mode)), h('span', { class: 'data' }, m.tag))) : [h('p', { class: 'muted' }, 'Nessuna memoria trovata, o la radio non permette di leggerle.')]);
  } }, 'Leggi dalla radio');

  // ---------- ricevitore ----------
  const modeSel = select(MODES, '', { onchange: () => run('rig.mode', { mode: modeSel.value }) }), modeRow = row('Modo', modeSel);
  updates.push(() => { modeSel.disabled = !rig.connected; if (document.activeElement !== modeSel) modeSel.value = MODES.some(m => m[0] === rig.mode) ? rig.mode : ''; });
  const widthSel = h('select', { onchange: () => set('width', +widthSel.value) }), widthRow = row('Larghezza filtro', widthSel); let wKind = '';
  updates.push(() => {
    const k = ['LSB', 'USB'].includes(rig.mode) ? 'ssb' : ['AM', 'AMN', 'FM', 'FMN', 'PKTFM', 'PKTFMN'].includes(rig.mode) ? '' : 'cw'; mark(widthRow, 'width'); widthSel.disabled = !usable('width') || !k;
    if (k !== wKind) { wKind = k; widthSel.replaceChildren(...(k === 'ssb' ? W_SSB : k ? W_CW : []).map((w, i) => h('option', { value: i, hidden: !i }, i ? w + ' Hz' : 'Predefinita'))); }
    if (!pending.width && document.activeElement !== widthSel) widthSel.value = String(v('width') ?? '');
  });
  const signed = x => (x > 0 ? '+' : '') + x + ' Hz';

  // il cursore comanda guadagno RF o squelch, come la manopola RF/SQL
  const rfS = slider('rf', 'Guadagno RF'), sqS = slider('sql', 'Squelch'), showKnob = () => { rfS.classList.toggle('hidden', knob.value !== 'rf'); sqS.classList.toggle('hidden', knob.value !== 'sql'); };
  const knob = select([['rf', 'Guadagno RF'], ['sql', 'Squelch']], opt.knob || 'rf', { title: 'Sceglie che cosa regola il cursore qui sotto', onchange: () => { opt.knob = knob.value; keep(); showKnob(); } }); showKnob();
  const withTag = (t, f) => { extra = t; const p = f(); extra = null; return p; };
  const actVfo = h('span', { class: 'pill' }), auto = h('button', { class: 'pill btn', title: 'Sceglie il modo abituale per questa frequenza', onclick: () => run('rig.mode', { mode: autoMode(rig.freq) }) }, 'AUTO');
  updates.push(() => { auto.disabled = !rig.connected; auto.classList.toggle('on', !!rig.connected && rig.mode === autoMode(rig.freq)); });
  const disp = h('section', { class: 'rpanel disp' }, h('header', null, h('b', null, 'Display della radio'), rxNote, rxBtn), video, lcd);
  const freq = h('section', { class: 'rpanel freqp' }, h('div', { class: 'pbody' }, h('div', { class: 'fhead' }, h('span', { class: 'lab' }, 'Frequenza attiva'), actVfo), h('div', { class: 'fmain' }, big, h('span', { class: 'muted' }, 'MHz'), freqIn('', () => want || rig.freq || 0), auto),
    h('hr'), h('div', { class: 'fhead' }, h('span', { class: 'lab' }, 'Sintonia elastica'), elState), h('div', { class: 'elrow' }, h('span', null, 'Giù'), el, h('span', null, 'Su')), h('p', null, 'Tira dal centro: più ti allontani, più corre. Rilascia per fermarti.'),
    h('hr'), h('div', { class: 'bands' }, bandBtns), h('div', { class: 'row' }, h('button', { title: 'Giù di un passo', onclick: () => nudge(-opt.step) }, '−'), stepSel, h('button', { title: 'Su di un passo', onclick: () => nudge(opt.step) }, '+'), h('span', { class: 'grow' }), tuneBtn, ptt)));
  const cols = [h('div', { class: 'rcol' }, freq), h('div', { class: 'rcol' })];
  // nella scheda SSB-CW: contest e registrazione dell'audio del QSO
  const hooks = {}, qsoBox = h('div', { class: 'qsobox' }), qso = entry(qsoBox, { embed: true, hooks, fixMode: kind.mode }), cb = addon ? contestBar(qso) : null;
  if (cb) Object.assign(hooks, { fill: q => cb.fill(q), saved: () => cb.saved(), checked: () => cb.refresh(), args: at => ({ rec: 'true', recFrom: at ? String(Math.floor(at)) : '' }) });
  const qsoP = h('section', { class: 'rpanel qsop' }, h('header', null, h('b', null, 'Nuovo QSO'), cb ? cb.btn : null), h('div', { class: 'pbody' }, cb ? cb.el : null, qsoBox));

  // ---------- avviso dal cluster: paese o banda che mancano, sulla banda attiva ----------
  const alertEl = h('div', { class: 'salert hidden' }), gone = new Set(), heard = new Set(); let alertKey = '', alertFirst = true;
  function beep(big) {
    try {
      const c = new AudioContext(), g = c.createGain(); g.connect(c.destination); g.gain.value = 0.12;
      (big ? [880, 1175, 880] : [988]).forEach((f, i) => { const o = c.createOscillator(); o.frequency.value = f; o.connect(g); o.start(c.currentTime + i * 0.16); o.stop(c.currentTime + i * 0.16 + 0.13); });
      setTimeout(() => c.close(), 1200);
    } catch { }
  }
  function drawAlert() {
    const b = rig.connected ? bandOf(rig.freq) : '', now = Date.now() / 1000;
    const l = b ? store.spots.filter(s => s.band === b && (s.newDxcc || s.newBand) && (kind.spots || ['SSB', 'CW']).includes(s.mode) && now - s.ts < 900 && !gone.has(s.key)).sort((x, y) => (y.newDxcc - x.newDxcc) || (y.ts - x.ts)) : [];
    const k = b + '|' + l.map(s => s.key + s.ts).join() + '|' + Math.floor(now / 60); if (k === alertKey) return; alertKey = k;
    let ring = 0; for (const s of l) if (!heard.has(s.key)) { heard.add(s.key); ring = Math.max(ring, s.newDxcc ? 2 : 1); }
    if (ring && !alertFirst && !(S.settings.alert && S.settings.alert.sound === false)) beep(ring === 2); alertFirst = false;
    alertEl.classList.toggle('hidden', !l.length);
    alertEl.replaceChildren(...l.slice(0, 3).map(s => h('div', { class: 'sal ' + (s.newDxcc ? 'snew' : 'sband') }, h('b', null, s.newDxcc ? 'Nuovo paese' : 'Nuova banda'), h('span', { class: 'mono call' }, s.call),
      h('span', null, `${(s.freq / 1000).toFixed(3)} MHz ${s.mode} · ${s.country} · ${Math.max(0, Math.round((now - s.ts) / 60))} min`),
      h('button', { class: 'small primary', title: 'La radio va su questa stazione e il nominativo passa al nuovo QSO', onclick: () => pickSpot(s) }, 'Vai'),
      h('button', { class: 'small ghost', title: 'Nascondi questo avviso', onclick: () => { gone.add(s.key); alertKey = ''; drawAlert(); } }, '×'))),
      ...(l.length > 3 ? [h('small', { class: 'muted' }, `e altre ${l.length - 3} stazioni`)] : []));
  }

  // ---------- ROS dell'antenna, per banda ----------
  const swrList = h('div', { class: 'swrlist' }), swrOn = h('input', { type: 'checkbox', onchange: () => call('swr.set', { on: swrOn.checked }).then(drawSwr).catch(e => toast(e.message, 'error')) });
  function drawSwr(r) {
    if (!r || disposed) return; swrOn.checked = r.on !== false;
    swrList.replaceChildren(...r.bands.length ? [h('div', { class: 'swrrow head' }, h('span', null, 'Banda'), h('span', null, 'Ultimo'), h('span', null, 'Abituale'), h('span', null, 'Quando')),
      ...r.bands.map(x => h('div', { class: 'swrrow' + (x.warn ? ' warn' : '') }, h('b', null, x.band), h('span', { class: 'mono' }, x.swr.toFixed(1)), h('span', { class: 'mono' }, x.ref != null ? x.ref.toFixed(1) : '—'),
        h('span', { class: 'muted' }, new Date(x.at * 1000).toLocaleDateString(undefined, { day: '2-digit', month: '2-digit' }) + ' ' + new Date(x.at * 1000).toLocaleTimeString(undefined, { hour: '2-digit', minute: '2-digit' }))))]
      : [h('p', { class: 'muted' }, 'Ancora nessuna misura: il ROS viene letto dalla radio a ogni trasmissione, in tutti i modi.')]);
  }
  const loadSwr = () => call('swr.status').then(drawSwr).catch(() => {});
  // ---------- opzioni ----------
  panel('rx', 'Ricevitore', two(modeRow, pick('agc', 'AGC', ['OFF', 'FAST', 'MID', 'SLOW', 'AUTO'])), two(pick('preamp', 'Ampl. RF / IPO', ['IPO', 'AMP1', 'AMP2']), pick('att', 'Attenuatore', ['OFF', '6 dB', '12 dB', '18 dB'])), two(row('Manopola RF/SQL', knob), h('div', null, rfS, sqS)), slider('af', 'Volume'));
  panel('filter', 'Filtri', widthRow, slider('shift', 'Spostamento IF', signed, [-1200, 1200, 20]), toggle('narrow', 'Filtro stretto'), toggle('notch', 'Notch manuale'), slider('notchHz', 'Frequenza notch', x => x + ' Hz'), toggle('contour', 'Contour'), slider('contourHz', 'Frequenza contour', x => x + ' Hz', [10, 3200, 10]), toggle('apf', 'APF (CW)'), slider('apfHz', 'Frequenza APF', signed));
  panel('vfo', 'Controllo VFO', vfoRow('A', () => st ? st.a : 0, () => st ? st.modeA : ''), vfoRow('B', () => st ? st.b : 0, () => st ? st.modeB : ''), row('Percorso RX / TX', splitSel), splitTxt, h('div', { class: 'three' }, op('AB', 'A → B'), op('SV', 'Scambia A/B'), op('BA', 'B → A')));
  withTag(memN, () => panel('mem', 'Memorie', h('div', { class: 'row' }, memBtn), mems));
  panel('scope', 'Display della radio', pick('meter', 'Misuratore mostrato sulla radio', METERS), pick('scMode', 'Scope / waterfall', SCOPES), two(pick('scSpan', 'Span', SPANS), pick('scSpeed', 'Velocità scope', SPEEDS)), slider('scLevel', 'Livello', x => (x > 0 ? '+' : '') + x + ' dB'), toggle('scHold', 'Fermo immagine'), h('hr'), h('div', { class: 'row vrow' }, vbtn, vsel), vhelp);
  panel('noise', 'Riduzione del rumore', toggle('nr', 'Riduzione digitale (DNR)'), slider('nrLevel', 'Livello DNR'), h('hr'), toggle('nb', 'Noise blanker'), slider('nbLevel', 'Livello NB'), h('hr'), toggle('dnf', 'Notch automatico (DNF)'));
  panel('clar', 'Clarifier', toggle('rit', 'Clarifier RX'), toggle('xit', 'Clarifier TX'), slider('clar', 'Scostamento', signed, [-9990, 9990, 10]), toggle('lock', 'Blocco manopola'));
  panel('tx', 'Trasmissione', slider('power', 'Potenza', x => x + ' W'), slider('mic', 'Guadagno microfono'), toggle('proc', 'Compressore'), slider('procLevel', 'Livello compressore'), toggle('vox', 'VOX'), slider('voxGain', 'Guadagno VOX'), toggle('moni', 'Monitor'), slider('moniLevel', 'Livello monitor'), toggle('tuner', 'Accordatore'));
  panel('swr', 'Antenna (ROS)', h('label', { class: 'chk' }, swrOn, 'Controlla il ROS a ogni trasmissione'), swrList, h('p', { class: 'muted' }, 'Avvisa se il ROS di una banda cambia molto rispetto ai giorni precedenti, oppure supera 3.'));
  panel('cw', 'CW', toggle('keyer', 'Keyer'), slider('speed', 'Velocità CW', x => x + ' WPM'), slider('pitch', 'Nota CW', x => x + ' Hz'), toggle('breakIn', 'Break-in'));
  // disposizione scelta dall'utente; un pannello nuovo finisce al suo posto predefinito
  const placed = new Set(); if (Array.isArray(opt.order) && opt.order.length === 2) opt.order.forEach((ids, i) => ids.forEach(id => { if (panels[id] && !placed.has(id)) { cols[i].append(panels[id]); placed.add(id); } }));
  // sotto la frequenza il VFO, sotto il ricevitore la riduzione del rumore; poi i pannelli che partono chiusi
  [['vfo', 'mem', 'filter', 'scope', 'swr'], ['rx', 'noise', 'clar', 'tx', 'cw']].forEach((ids, i) => ids.forEach(id => { if (!placed.has(id)) cols[i].append(panels[id]); }));
  // la pagina CW aggiunge qui la lettura e la trasmissione da tastiera
  const more = addon ? addon({ scope: sc, qso, contest: cb, mode: () => rig.connected ? rig.mode : '', inCw: () => rig.connected ? ['CW', 'CWR'].includes(rig.mode) : null, toCw: () => run('rig.mode', { mode: 'CW' }).then(refresh), toMode: m => run('rig.mode', { mode: m }).then(refresh) }) : null; if (more) view.classList.add('cwpage');
  // scheda SSB-CW: quattro riquadri da allargare, alzare e scambiare di posto
  let body;
  if (more) {
    const ctl = h('section', { class: 'rpanel ctlp' }, h('header', null, h('b', null, 'Comandi della radio')), h('div', { class: 'ropts' }, cols));
    const right = more.side || qsoP; // l'SSTV mette la trasmissione al posto del nuovo QSO
    const q = quad({ disp: { el: disp, head: disp.firstChild }, qso: { el: right, head: right.firstChild }, cw: { el: more.el, head: more.el.firstChild }, ctl: { el: ctl, head: ctl.firstChild } }, ['disp', 'cw', 'qso', 'ctl']);
    bandBar.append(h('button', { class: 'ghost', title: 'Rimette i quattro riquadri al loro posto e alla misura di partenza', onclick: () => q.reset() }, 'Disposizione di partenza'));
    body = h('div', { class: 'rgrid quadgrid' }, q.el);
  } else body = h('div', { class: 'rgrid' }, h('div', { class: 'rleft' }, disp, h('div', { class: 'ropts' }, cols)), qsoP);
  const none = h('div', { class: 'empty hidden' }, h('b', null, 'La radio non è configurata'), h('p', null, 'Collega la FT-710 con il cavo USB e attivala nelle impostazioni: il programma la trova da solo.'), h('button', { class: 'primary', onclick: () => nav('settings') }, 'Apri le impostazioni'));
  view.append(h('div', { class: 'remote' }, head, warn, addon ? alertEl : null, none, body));

  function draw() {
    if (disposed) return;
    const c = !!rig.connected; none.classList.toggle('hidden', !!rig.enabled); body.classList.toggle('hidden', !rig.enabled); head.classList.toggle('hidden', !rig.enabled); if (!rig.enabled) { warn.classList.add('hidden'); return; }
    model.textContent = c && rig.model ? (rig.model.startsWith('FT') ? 'Yaesu ' : '') + rig.model : 'Radio'; actVfo.textContent = 'VFO ' + (st && st.onB ? 'B' : 'A'); dot.className = 'catdot ' + (c ? 'ok' : 'bad'); dot.textContent = c ? 'CAT collegato' : 'Radio non collegata'; dot.title = rig.error || '';
    const txt = !c ? (rig.error || 'In attesa della radio…') : st && !st.full ? 'Con questo collegamento si comandano solo frequenza e modo. Per tutti i comandi scegli il collegamento diretto Yaesu nelle impostazioni.' : st && st.rx && st.wanted && rig.mode !== st.wanted ? `Il ricevitore è acceso e per FT8, FT4 e FT2 serve ${rigMode(st.wanted)}: chiamando una stazione la radio ci torna da sola.` : '';
    warn.textContent = txt; warn.classList.toggle('hidden', !txt);
    body.classList.toggle('off', !c); body.classList.toggle('limited', !!st && !st.full);
    offBtn.textContent = c ? 'OFF' : 'ON'; offBtn.title = c ? 'Spegni la radio' : 'Accendi la radio'; offBtn.classList.toggle('ison', !c); offBtn.classList.toggle('hidden', !!st && st.omni); ptt.disabled = !c; tuneBtn.disabled = !c || !st || !st.full;
    if (!want) drawFreq(rig.freq || 0);
    const onB = st && st.onB, tb = !!rig.split !== !!onB, tf = st && st.full ? (tb ? st.b : st.a) : rig.freq, tm = st && st.full ? (tb ? st.modeB : st.modeA) : rig.mode, air = !!(S.tx && S.tx.on) || (st && st.mox);
    const lsb = ['LSB', 'PKTLSB', 'CWR', 'RTTY'].includes(rig.mode), w = v('width'), ssb = ['LSB', 'USB'].includes(rig.mode);
    lcd.classList.toggle('air', !!air); rxMode.textContent = rigMode(rig.mode) || '—'; rxF.textContent = rig.freq ? dots(want || rig.freq).join('.') : '--.---.---'; txMode.textContent = rigMode(tm) || '—'; txF.textContent = tf ? dots(tf).join('.') : '--.---.---';
    power.textContent = air && rig.watt != null ? Math.round(rig.watt) + ' W' : usable('power') ? `RF ${v('power')} W` : 'RF POWER';
    if (air && rig.swr != null) hand.swr(rig.swr); else hand.s(air ? null : rig.s); hand.el.setAttribute('aria-label', rig.s == null ? '' : sUnits(rig.s));
    tuneL.textContent = [v('tuner') && 'TUNE', v('nr') && 'DNR', v('nb') && 'NB', v('narrow') && 'NAR', rig.split && 'SPLIT', air && rig.alc != null && 'ALC ' + Math.round(rig.alc * 100) + '%'].filter(Boolean).join('  ');
    scopeL.textContent = usable('scMode') ? [v('scMode') < 3 && '3DSS', POS[parts(v('scMode'))[1]], usable('scSpeed') && SPD[v('scSpeed')], usable('scSpan') && 'SPAN ' + SPANS[v('scSpan')].replace(' ', '')].filter(Boolean).join(' ') : '';
    // in CW la frequenza indicata corrisponde alla nota, non a 0 Hz; nei modi RTTY della radio corrisponde al mark (2125 Hz di solito)
    const base = ['CW', 'CWR'].includes(rig.mode) ? v('pitch') || 700 : ['RTTY', 'RTTYR'].includes(rig.mode) ? +((S.settings.rtty || {}).markHz) || 2125 : 0; lab.draw({ f: rig.connected ? want || rig.freq : 0, lsb, base, spots: store.spots, on: store.cluster.connected || store.web });
    sc.set({ span: lab.span() * 1000, base, dial: rig.freq || 0, lsb, mark: !kind.mode && ['PKTUSB', 'PKTLSB'].includes(rig.mode) && S.tx ? S.tx.freq : null, shift: v('shift') || 0, width: (ssb ? W_SSB : W_CW)[w || 0] || 3000 });
    for (const f of updates) f(); if (more) { more.draw(); drawAlert(); }
  }

  let loading = false;
  async function refresh() { if (loading || disposed || busy) return; loading = true; try { const r = await call('rig.panel'); if (!busy && !disposed) { st = r; rig = r.rig; draw(); } } catch { } loading = false; startMode(); }
  // dopo un cambio di pulsante: la radio va nel modo scelto sulla banda in cui è
  function startMode() { const k = kind.start; if (!k || disposed || !rig.connected) return; kind.start = null; goBand(bandOf(rig.freq) || bandSel.value, k); }
  const timer = setInterval(() => { if (!document.hidden) refresh(); }, 700);
  const rxPoll = () => call('rx.listen').then(r => { if (!disposed) wfFormat(r); }).catch(() => {}), rxTimer = setInterval(rxPoll, 3000);
  const offs = [on('rig', r => { rig = r; draw(); }), on('listen.line', line), on('listen', wfFormat), on('spot', () => draw()), on('tx', () => draw()), on('swr', drawSwr), on('rig.mox', m => { if (st) st.mox = m.on; if (!m.on && moxDown) { moxDown = false; clearInterval(moxTimer); ptt.classList.remove('active'); } draw(); })];
  draw(); drawVideo(); refresh(); rxPoll(); loadSwr(); if (opt.video) startVideo(opt.video, true);
  return () => { pttOff(); stopElastic(); disposed = true; clearInterval(timer); clearInterval(rxTimer); removeEventListener('blur', pttOff); offs.forEach(f => f()); if (more) more.close(); if (cb) cb.close(); qso(); hand.close(); sc.close(); dropStream(); };
}
