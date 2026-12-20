import { S, call, on, h, toast, select, bandOf, rigMode, nav, confirmDialog } from './core.js';
import { waterfall } from './waterfall.js';

const MODES = [['LSB', 'LSB'], ['USB', 'USB'], ['CW', 'CW-U'], ['CWR', 'CW-L'], ['PKTUSB', 'DATA-U'], ['PKTLSB', 'DATA-L'], ['RTTY', 'RTTY-L'], ['RTTYR', 'RTTY-U'], ['AM', 'AM'], ['AMN', 'AM-N'], ['FM', 'FM'], ['FMN', 'FM-N'], ['PKTFM', 'DATA-FM']];
const BANDS = ['160m', '80m', '60m', '40m', '30m', '20m', '17m', '15m', '12m', '10m', '6m'];
const W_SSB = [0, 300, 400, 600, 850, 1100, 1200, 1500, 1650, 1800, 1950, 2100, 2200, 2300, 2400, 2500, 2600, 2700, 2800, 2900, 3000, 3200, 3500, 4000];
const W_CW = [0, 50, 100, 150, 200, 250, 300, 350, 400, 450, 500, 600, 800, 1200, 1400, 1700, 2000, 2400, 3000, 3200, 3500, 4000];
const SPANS = ['1 kHz', '2 kHz', '5 kHz', '10 kHz', '20 kHz', '50 kHz', '100 kHz', '200 kHz', '500 kHz', '1 MHz'];
const SCOPES = ['3DSS · centro', '3DSS · cursore', '3DSS · fisso', 'Waterfall · centro', 'Waterfall · centro, medio', 'Waterfall · centro, piccolo', 'Waterfall · cursore', 'Waterfall · cursore, medio', 'Waterfall · cursore, piccolo', 'Waterfall · fisso', 'Waterfall · fisso, medio', 'Waterfall · fisso, piccolo'];
const STEPS = [1, 10, 100, 500, 1000, 2500, 5000, 10000];
const KEY = 'dxstation.radio';
const opt = Object.assign({ order: [], shut: [], step: 100, video: '' }, (() => { try { return JSON.parse(localStorage.getItem(KEY)) || {}; } catch { return {}; } })());
const keep = () => { try { localStorage.setItem(KEY, JSON.stringify(opt)); } catch { } };
const dots = mhz => { const s = String(Math.round(mhz * 1e6)).padStart(7, '0'); return [s.slice(0, -6), s.slice(-6, -3), s.slice(-3)]; };
const sUnits = s => s >= 0 ? `S9${s > 0 ? '+' + Math.round(s) : ''}` : `S${Math.max(0, Math.round(9 + s / 6))}`;

/** Comando della radio dal PC: ogni valore mostrato è quello riletto dalla radio. */
export default function (view) {
  view.classList.add('radiopage');
  let st = null, disposed = false, busy = 0, rxst = null, rig = S.rig || {};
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

  function toggle(id, label, onText = 'Acceso', offText = 'Spento') {
    const b = h('button', { class: 'sw', onclick: () => set(id, v(id) ? 0 : 1) }), el = row(label, b);
    updates.push(() => { mark(el, id); b.disabled = !usable(id); b.classList.toggle('active', !!v(id)); b.textContent = !usable(id) ? '—' : v(id) ? onText : offText; });
    return el;
  }
  function choice(id, label, names) {
    const bs = names.map((n, i) => h('button', { onclick: () => set(id, i) }, n)), el = row(label, h('div', { class: 'seg' }, bs));
    updates.push(() => { mark(el, id); bs.forEach((b, i) => { b.disabled = !usable(id); b.classList.toggle('active', v(id) === i); }); });
    return el;
  }
  function pick(id, label, names) {
    const s = select(names.map((n, i) => [String(i), n]), '', { onchange: () => set(id, +s.value) }), el = row(label, s);
    updates.push(() => { mark(el, id); s.disabled = !usable(id); if (!pending[id]) s.value = String(v(id) ?? ''); });
    return el;
  }
  function slider(id, label, fmt = x => x, scale) {
    const r = h('input', { type: 'range', oninput: () => { out.textContent = fmt(+r.value); set(id, +r.value); } }), out = h('b', { class: 'mono' }), el = row(label, r, out); let ready = false;
    updates.push(() => {
      const g = st && st.ranges[id]; if (g && !ready) { [r.min, r.max, r.step] = scale || g; ready = true; }
      mark(el, id); r.disabled = !usable(id); if (usable(id) && !pending[id]) { r.value = v(id); out.textContent = fmt(v(id)); } else if (!usable(id)) out.textContent = '—';
    });
    return el;
  }
  const pct = x => Math.round(x / 255 * 100) + '%';

  // ---------- pannelli: si chiudono e si spostano, e la disposizione resta ----------
  const panels = {};
  function panel(id, title, ...kids) {
    const body = h('div', { class: 'pbody' }, ...kids), chev = h('button', { class: 'chev', title: 'Apre o chiude il pannello', onclick: () => { opt.shut = opt.shut.includes(id) ? opt.shut.filter(x => x !== id) : [...opt.shut, id]; keep(); shut(); } });
    const el = h('section', { class: 'rpanel', 'data-id': id }, h('header', null, h('span', { class: 'grip', title: 'Trascina per spostare il pannello' }, '⠿'), h('b', null, title), chev), body);
    const shut = () => { const c = opt.shut.includes(id); el.classList.toggle('shut', c); chev.textContent = c ? '▸' : '▾'; }; shut();
    const head = el.firstChild; head.draggable = true;
    head.addEventListener('dragstart', e => { e.dataTransfer.setData('text/plain', id); e.dataTransfer.effectAllowed = 'move'; el.classList.add('drag'); });
    head.addEventListener('dragend', () => el.classList.remove('drag'));
    el.addEventListener('dragover', e => e.preventDefault());
    el.addEventListener('drop', e => {
      e.preventDefault(); const from = panels[e.dataTransfer.getData('text/plain')]; if (!from || from === el) return;
      const r = el.getBoundingClientRect(); el.parentNode.insertBefore(from, e.clientY < r.top + r.height / 2 ? el : el.nextSibling);
      opt.order = cols.map(c => [...c.children].map(x => x.dataset.id)); keep();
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
  const el = h('input', { type: 'range', min: '-100', max: '100', value: '0', class: 'elastic' }); let elTimer = 0, elAcc = 0;
  const stopElastic = () => { clearInterval(elTimer); elTimer = 0; elAcc = 0; el.value = 0; };
  el.addEventListener('input', () => { if (!elTimer) elTimer = setInterval(() => {
    const x = +el.value / 100; if (Math.abs(x) < .04) return; elAcc += Math.sign(x) * 10 ** (1 + Math.abs(x) * 3.7) * .1; // da una decina di Hz a circa 50 kHz al secondo
    const hz = Math.trunc(elAcc / 10) * 10; if (hz) { elAcc -= hz; nudge(hz); }
  }, 100); });
  for (const ev of ['pointerup', 'pointercancel', 'change', 'blur']) el.addEventListener(ev, stopElastic);

  const bandBtns = BANDS.map(b => h('button', { onclick: () => run('rig.band', { band: b }) }, b.replace('m', '')));
  updates.push(() => bandBtns.forEach((b, i) => { b.disabled = !st || !st.full || !rig.connected; b.classList.toggle('active', bandOf(rig.freq) === BANDS[i]); }));

  // ---------- display ----------
  const ms = h('div', { class: 'smeter' }, h('i'), h('div', { class: 'scale' }, ['1', '3', '5', '7', '9', '+20', '+40', '+60'].map(x => h('span', null, x)))), msText = h('b', { class: 'mono' }), boxes = h('div', { class: 'boxes' });
  const lcd = h('div', { class: 'lcd' }), txInfo = h('div', { class: 'txinfo mono' }), lcdMode = h('b', { class: 'lmode' }), lcdVfo = h('span', { class: 'lvfo' });
  const meters = h('div', { class: 'tmeters' });
  const wfHost = h('div', { class: 'radiowf' }), wfNote = h('div', { class: 'wfhint' });
  let wf = null, bins = 0;
  const wfFormat = r => { rxst = r; if (wf) { if (bins !== r.bins) { bins = r.bins; wf.format(r.bins, r.maxHz); } wf.slot(r.slot); } wfHost.classList.toggle('hidden', !r.running || !!stream); drawHint(); if (wf && r.running) wf.size(); };
  const drawHint = () => { wfNote.classList.toggle('hidden', !!stream || !!(rxst && rxst.running)); };
  wfNote.append('Il waterfall dell\'audio compare qui quando il ricevitore è acceso. ', h('button', { class: 'small', onclick: async () => { try { wfFormat(await call('rx.start')); } catch (e) { toast(e.message, 'error', 7000); } } }, 'Avvia la ricezione'));
  wf = waterfall(() => {}); wfHost.append(wf.el);
  const line = d => { const raw = atob(d), b = new Uint8Array(raw.length); for (let k = 0; k < b.length; k++) b[k] = raw.charCodeAt(k); wf.push(b, Date.now()); };

  // schermo vero della radio: uscita video della FT-710 collegata a un acquisitore HDMI/USB
  const video = h('video', { class: 'rvideo hidden', autoplay: true, muted: true, playsinline: true }); let stream = null;
  const vsel = h('select', { title: 'Acquisitore video', onchange: () => startVideo(vsel.value) }), vbtn = h('button', { class: 'small', onclick: () => stream ? stopVideo(true) : startVideo(opt.video) });
  const vhelp = h('div', { class: 'muted vhelp' }, 'Per vedere lo schermo vero della radio collega la sua uscita video a un acquisitore HDMI/USB, poi premi il pulsante. Via CAT lo schermo non si può leggere.');
  function drawVideo() { video.classList.toggle('hidden', !stream); lcd.classList.toggle('hidden', !!stream); vsel.classList.toggle('hidden', !stream); vhelp.classList.toggle('hidden', !!stream); vbtn.textContent = stream ? 'Torna al display del programma' : 'Mostra lo schermo della radio'; wfHost.classList.toggle('hidden', !!stream || !(rxst && rxst.running)); drawHint(); }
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
  lcd.append(h('div', { class: 'lrow' }, ms, msText), h('div', { class: 'lmain' }, h('div', { class: 'lleft' }, lcdVfo, lcdMode), big, txInfo), boxes, meters);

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
  const dot = h('span', { class: 'catdot' }), model = h('b', { class: 'rmodel' });
  const offBtn = h('button', { onclick: async () => { const on = rig.connected; if (on && !await confirmDialog('Spegnere la radio?', 'Se è accesa anche la trasmissione, si ferma.', 'Spegni', true)) return; await run('rig.power', { on: !on }); refresh(); } });
  const head = h('div', { class: 'toolbar rhead' }, model, dot, h('span', { class: 'grow' }), ptt, offBtn, h('button', { onclick: () => nav('settings') }, 'Impostazioni'));
  const warn = h('div', { class: 'rwarn hidden' });

  // ---------- VFO ----------
  const vfoRow = (n, f, m) => { const i = freqIn(n, f), mode = h('span', { class: 'mono muted' }), b = h('button', { onclick: () => run('rig.vfo', { op: n }) }, 'RX su ' + n); updates.push(() => { mode.textContent = rigMode(m()); b.disabled = !rig.connected; b.classList.toggle('active', !!st && st.onB === (n === 'B')); }); return h('div', { class: 'vfo' }, h('b', null, 'VFO ' + n), i, mode, b); };
  const splitSel = select([['simplex', 'Stesso VFO'], ['split', 'Split']], 'simplex', { title: 'VFO usato per trasmettere', onchange: () => run('rig.vfo', { op: splitSel.value }) });
  updates.push(() => { splitSel.disabled = !rig.connected; splitSel.value = rig.split ? 'split' : 'simplex'; const b = st && st.onB; splitSel.options[0].textContent = `Stesso VFO · ${b ? 'B' : 'A'}`; splitSel.options[1].textContent = `Split · RX ${b ? 'B' : 'A'} → TX ${b ? 'A' : 'B'}`; });
  const op = (o, text) => { const b = h('button', { onclick: () => run('rig.vfo', { op: o }) }, text); updates.push(() => { b.disabled = !rig.connected; }); return b; };

  // ---------- memorie ----------
  const mems = h('div', { class: 'mems' }, h('p', { class: 'muted' }, 'Leggi le memorie salvate nella radio, poi fai clic su una per sintonizzarla.'));
  const memBtn = h('button', { onclick: async () => {
    memBtn.disabled = true; memBtn.textContent = 'Lettura…'; const l = await run('rig.memories'); memBtn.disabled = false; memBtn.textContent = 'Leggi dalla radio'; if (!Array.isArray(l)) return;
    mems.replaceChildren(...l.length ? l.map(m => h('button', { class: 'mem', onclick: () => run('rig.recall', { mhz: m.mHz, mode: m.mode }) }, h('b', { class: 'mono' }, String(m.no).padStart(2, '0')), h('span', { class: 'mono freq' }, m.mHz.toFixed(4)), h('span', { class: 'muted' }, rigMode(m.mode)), h('span', { class: 'data' }, m.tag))) : [h('p', { class: 'muted' }, 'Nessuna memoria trovata, o la radio non permette di leggerle.')]);
  } }, 'Leggi dalla radio');

  // ---------- ricevitore ----------
  const modeSel = select(MODES, '', { onchange: () => run('rig.mode', { mode: modeSel.value }) }), modeRow = row('Modo', modeSel);
  updates.push(() => { modeSel.disabled = !rig.connected; if (document.activeElement !== modeSel) modeSel.value = MODES.some(m => m[0] === rig.mode) ? rig.mode : ''; });
  const widthSel = h('select', { onchange: () => set('width', +widthSel.value) }), widthRow = row('Larghezza filtro', widthSel); let wKind = '';
  updates.push(() => {
    const k = ['LSB', 'USB'].includes(rig.mode) ? 'ssb' : ['AM', 'AMN', 'FM', 'FMN', 'PKTFM', 'PKTFMN'].includes(rig.mode) ? '' : 'cw'; mark(widthRow, 'width'); widthSel.disabled = !usable('width') || !k;
    if (k !== wKind) { wKind = k; widthSel.replaceChildren(...(k === 'ssb' ? W_SSB : k ? W_CW : []).map((w, i) => h('option', { value: i }, i ? w + ' Hz' : 'Predefinita'))); }
    if (!pending.width && document.activeElement !== widthSel) widthSel.value = String(v('width') ?? '');
  });
  const signed = x => (x > 0 ? '+' : '') + x + ' Hz';

  const cols = [h('div', { class: 'rcol' }), h('div', { class: 'rcol' }), h('div', { class: 'rcol' })];
  const build = [
    [panel('display', 'Display della radio', video, lcd, wfHost, wfNote, h('div', { class: 'row vrow' }, vbtn, vsel), vhelp),
      panel('freq', 'Frequenza attiva', h('div', { class: 'row' }, freqIn('', () => want || rig.freq || 0), h('span', { class: 'muted' }, 'MHz'), h('button', { title: 'Giù di un passo', onclick: () => nudge(-opt.step) }, '−'), stepSel, h('button', { title: 'Su di un passo', onclick: () => nudge(opt.step) }, '+')),
        h('div', { class: 'bands' }, bandBtns), h('div', { class: 'ctl el' }, h('span', { class: 'lab' }, 'Sintonia elastica'), el), h('p', { class: 'muted' }, 'Tira dal centro: più ti allontani, più corre. Rilascia per fermarti.'))],
    [panel('rx', 'Ricevitore', modeRow, widthRow, choice('preamp', 'Preamplificatore', ['IPO', 'AMP1', 'AMP2']), choice('att', 'Attenuatore', ['No', '6 dB', '12 dB', '18 dB']), choice('agc', 'AGC', ['No', 'Veloce', 'Medio', 'Lento', 'Auto']), slider('af', 'Volume', pct), slider('rf', 'Guadagno RF', pct), slider('sql', 'Squelch', x => x + '%')),
      panel('noise', 'Riduzione del rumore', toggle('nr', 'DNR'), slider('nrLevel', 'Livello DNR'), toggle('nb', 'Noise blanker'), slider('nbLevel', 'Livello NB'), toggle('dnf', 'Notch automatico (DNF)')),
      panel('filter', 'Filtri', slider('shift', 'Spostamento IF', signed, [-1200, 1200, 20]), toggle('narrow', 'Filtro stretto'), toggle('notch', 'Notch manuale'), slider('notchHz', 'Frequenza notch', x => x + ' Hz'), toggle('contour', 'Contour'), slider('contourHz', 'Frequenza contour', x => x + ' Hz', [10, 3200, 10]), toggle('apf', 'APF (CW)'), slider('apfHz', 'Frequenza APF', signed))],
    [panel('vfo', 'VFO', vfoRow('A', () => st ? st.a : 0, () => st ? st.modeA : ''), vfoRow('B', () => st ? st.b : 0, () => st ? st.modeB : ''), row('Trasmissione', splitSel), h('div', { class: 'row' }, op('AB', 'A → B'), op('SV', 'Scambia A/B'), op('BA', 'B → A')), toggle('rit', 'Clarifier RX'), toggle('xit', 'Clarifier TX'), slider('clar', 'Scostamento', signed, [-9990, 9990, 10]), toggle('lock', 'Blocco manopola')),
      panel('tx', 'Trasmissione', slider('power', 'Potenza', x => x + ' W'), slider('mic', 'Guadagno microfono'), toggle('proc', 'Compressore'), slider('procLevel', 'Livello compressore'), toggle('vox', 'VOX'), slider('voxGain', 'Guadagno VOX'), toggle('moni', 'Monitor'), slider('moniLevel', 'Livello monitor'), toggle('tuner', 'Accordatore'), h('div', { class: 'row' }, tuneBtn)),
      panel('cw', 'CW', toggle('keyer', 'Keyer'), slider('speed', 'Velocità CW', x => x + ' WPM'), slider('pitch', 'Nota CW', x => x + ' Hz'), toggle('breakIn', 'Break-in')),
      panel('mem', 'Memorie', h('div', { class: 'row' }, memBtn), mems),
      panel('scope', 'Schermo della radio', pick('scMode', 'Scope', SCOPES), pick('scSpan', 'Span', SPANS), pick('scSpeed', 'Velocità scope', ['Lenta 1', 'Lenta 2', 'Veloce 1', 'Veloce 2', 'Veloce 3']), slider('scLevel', 'Livello', x => (x > 0 ? '+' : '') + x + ' dB'), toggle('scHold', 'Fermo immagine'))],
  ];
  // disposizione scelta dall'utente; un pannello nuovo finisce al suo posto predefinito
  const placed = new Set(); if (Array.isArray(opt.order) && opt.order.length === 3) opt.order.forEach((ids, i) => ids.forEach(id => { if (panels[id] && !placed.has(id)) { cols[i].append(panels[id]); placed.add(id); } }));
  build.forEach((ps, i) => ps.forEach(p => { if (!placed.has(p.dataset.id)) cols[i].append(p); }));
  const body = h('div', { class: 'rgrid' }, cols);
  const none = h('div', { class: 'empty hidden' }, h('b', null, 'La radio non è configurata'), h('p', null, 'Collega la FT-710 con il cavo USB e attivala nelle impostazioni: il programma la trova da solo.'), h('button', { class: 'primary', onclick: () => nav('settings') }, 'Apri le impostazioni'));
  view.append(head, warn, none, body);

  function draw() {
    if (disposed) return;
    const c = !!rig.connected; none.classList.toggle('hidden', !!rig.enabled); body.classList.toggle('hidden', !rig.enabled); head.classList.toggle('hidden', !rig.enabled); if (!rig.enabled) { warn.classList.add('hidden'); return; }
    model.textContent = c && rig.model ? (rig.model.startsWith('FT') ? 'Yaesu ' : '') + rig.model : 'Radio'; dot.className = 'catdot ' + (c ? 'ok' : 'bad'); dot.textContent = c ? 'CAT collegato' : 'Radio non collegata'; dot.title = rig.error || '';
    const txt = !c ? (rig.error || 'In attesa della radio…') : st && !st.full ? 'Con questo collegamento si comandano solo frequenza e modo. Per tutti i comandi scegli il collegamento diretto Yaesu nelle impostazioni.' : st && st.rx && st.wanted && rig.mode !== st.wanted ? `Il ricevitore è acceso e per FT8, FT4 e FT2 serve ${rigMode(st.wanted)}: chiamando una stazione la radio ci torna da sola.` : '';
    warn.textContent = txt; warn.classList.toggle('hidden', !txt);
    body.classList.toggle('off', !c); body.classList.toggle('limited', !!st && !st.full);
    offBtn.textContent = c ? 'Spegni la radio' : 'Accendi la radio'; offBtn.classList.toggle('hidden', !!st && st.omni); ptt.disabled = !c; tuneBtn.disabled = !c || !st || !st.full;
    if (!want) drawFreq(rig.freq || 0);
    const onB = st && st.onB, tb = !!rig.split !== !!onB, tf = st && st.full ? (tb ? st.b : st.a) : rig.freq, tm = st && st.full ? (tb ? st.modeB : st.modeA) : rig.mode, air = !!(S.tx && S.tx.on) || (st && st.mox);
    lcd.classList.toggle('air', !!air); lcdVfo.textContent = 'VFO ' + (onB ? 'B' : 'A') + (air ? ' · TX' : ' · RX'); lcdMode.textContent = rigMode(rig.mode); txInfo.replaceChildren(h('span', null, 'TX'), tf ? dots(tf).join('.') : '—', h('small', null, rigMode(tm)), rig.split ? h('em', null, 'SPLIT') : '');
    const s = rig.s; ms.firstChild.style.width = s == null ? '0' : Math.max(0, Math.min(100, s < 0 ? (s + 54) / 54 * 56 : 56 + s / 60 * 44)) + '%'; msText.textContent = s == null ? '' : sUnits(s);
    const bar = (n, p, t, bad) => h('span', null, n, h('div', { class: 'meter' }, h('i', { class: bad ? 'bad' : '', style: `width:${Math.max(0, Math.min(100, p * 100))}%` })), h('b', { class: 'mono' }, t));
    meters.replaceChildren(...[rig.watt != null && bar('PO', rig.watt / 100, Math.round(rig.watt) + ' W'), rig.swr != null && bar('SWR', (rig.swr - 1) / 3, rig.swr.toFixed(1), rig.swr > 2.5), rig.alc != null && bar('ALC', rig.alc, Math.round(rig.alc * 100) + '%', rig.alc > .5)].filter(Boolean));
    const box = (k, t, on) => h('span', { class: on ? 'on' : '' }, h('small', null, k), h('b', null, t)), x = (id, f, on = a => !!a) => usable(id) ? f(v(id), on) : null;
    boxes.replaceChildren(...[x('power', a => box('RF POWER', a + ' W')), x('preamp', a => box('RF AMP', ['IPO', 'AMP1', 'AMP2'][a], a)), x('att', a => box('ATT', a ? a * 6 + ' dB' : 'OFF', a)), x('agc', a => box('AGC', ['OFF', 'FAST', 'MID', 'SLOW', 'AUTO'][a])), x('nr', a => box('DNR', a ? v('nrLevel') : 'OFF', a)), x('nb', a => box('NB', a ? 'ON' : 'OFF', a)), x('dnf', a => box('DNF', a ? 'ON' : 'OFF', a)), x('shift', a => box('SHIFT', a, a)), x('rit', a => box('CLAR', a || v('xit') ? signed(v('clar') || 0) : 'OFF', a || v('xit'))), x('tuner', a => box('TUNER', a ? 'ON' : 'OFF', a))].filter(Boolean));
    for (const f of updates) f();
  }

  let loading = false;
  async function refresh() { if (loading || disposed || busy) return; loading = true; try { const r = await call('rig.panel'); if (!busy && !disposed) { st = r; rig = r.rig; draw(); } } catch { } loading = false; }
  const timer = setInterval(() => { if (!document.hidden) refresh(); }, 700);
  const rxPoll = () => call('rx.status').then(r => { if (!disposed) wfFormat(r); }).catch(() => {}), rxTimer = setInterval(rxPoll, 3000);
  const offs = [on('rig', r => { rig = r; draw(); }), on('rx.line', line), on('rx', wfFormat), on('decode', d => wf.label(d)), on('tx', () => draw()), on('rig.mox', m => { if (st) st.mox = m.on; if (!m.on && moxDown) { moxDown = false; clearInterval(moxTimer); ptt.classList.remove('active'); } draw(); })];
  draw(); drawVideo(); refresh(); rxPoll(); if (opt.video) startVideo(opt.video, true);
  return () => { pttOff(); stopElastic(); disposed = true; clearInterval(timer); clearInterval(rxTimer); removeEventListener('blur', pttOff); offs.forEach(f => f()); wf.close(); dropStream(); };
}
