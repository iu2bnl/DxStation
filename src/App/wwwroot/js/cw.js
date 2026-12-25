import { S, call, on, h, t, toast, select, field, download, openModal, closeModal } from './core.js';
import radio from './radio.js';
import { voiceSetup, VNAMES } from './voice.js';

const MACROS = [
  ['CQ SHORT', 'CQ CQ DE {MYCALL} {MYCALL} K'], ['CQ LONG', 'CQ CQ CQ DE {MYCALL} {MYCALL} {MYCALL} CQ CQ CQ DE {MYCALL} {MYCALL} {MYCALL} PSE K'], ['ANSWER', '{CALL} DE {MYCALL} {MYCALL} K'],
  ['QSO', '{CALL} DE {MYCALL} = TNX FER CALL = UR RST {RST} {RST} = NAME {MYNAME} {MYNAME} = QTH {MYQTH} {MYQTH} = HW? {CALL} DE {MYCALL} K'], ['73', '{CALL} DE {MYCALL} 73 TU <SK>'], ['THX', '{CALL} TNX FER QSO 73 DE {MYCALL} <SK>'],
  ['REPEAT', '{CALL} DE {MYCALL} PSE RPT AGN K'], ['QSO SHORT', '{CALL} UR {RST} {RST} TU'], ['MY CALLSIGN', '{MYCALL}'], ['5NN', '5NN TU'], ['RAPPORTO', 'UR RST {RST} {RST}'], ['CIAO', '{CALL} CIAO CIAO 73 <SK>'],
];
// testi da contest: {NR} è il numero progressivo, {EXCH} lo scambio fisso
const CMACROS = [
  ['CQ TEST', 'CQ TEST {MYCALL} {MYCALL} TEST'], ['SCAMBIO', '{CALL} 5NN {NR}'], ['TU', 'TU {MYCALL}'], ['MY CALL', '{MYCALL}'], ['HIS CALL', '{CALL}'], ['NR', '{NR} {NR}'],
  ['?', '?'], ['AGN', 'AGN'], ['NR?', 'NR?'], ['CALL?', 'CL?'], ['SCAMBIO FISSO', '{CALL} 5NN {EXCH}'], ['QRL?', 'QRL?'],
];
const PHONE = ['LSB', 'USB', 'AM', 'AMN', 'FM', 'FMN'];
const CALL = /^(?:[A-Z0-9]{1,3}\/)?(?:[A-Z]{1,2}|[A-Z]\d|\d[A-Z])\d{1,3}[A-Z]{1,4}(?:\/[A-Z0-9]{1,4})?$/, RST = /^[1-5][1-9N][1-9N]$/;
const COLORS = ['#34d399', '#f5a623', '#60a5fa', '#f472b6', '#c084fc', '#facc15'];

/** Scheda SSB-CW: i comandi della radio, il nuovo QSO, la lettura del CW e la trasmissione da tastiera. */
export default (view, params) => radio(view, params, cwPanel);

function cwPanel({ scope, qso, inCw, toCw, contest, mode }) {
  let light = { on: false, tone: 0, tail: '', rest: '' }, set = S.settings.cw || {}, wasTx = false, trace = '', voice = { on: false, playing: 0, slots: [], settings: {} };
  const lines = new Map(), own = () => (S.settings.callsign || '').toUpperCase();
  const inContest = () => !!(contest && contest.get().on), phone = () => PHONE.includes(mode());
  const macros = () => { if (inContest()) { const c = S.settings.contest || {}; return CMACROS.map((m, i) => c.macros && c.macros[i] || m); } return MACROS.map((m, i) => set.macros && set.macros[i] || m); };
  const vname = i => (voice.settings && voice.settings.names && voice.settings.names[i]) || VNAMES[i];

  // ---------- lettura ----------
  const read = h('div', { class: 'cwread mono' }), empty = h('div', { class: 'cwempty' }), info = h('span', { class: 'cwinfo mono' });
  const word = w => {
    if (w === own()) return h('b', { class: 'me' }, w);
    if (CALL.test(w)) return h('button', { class: 'cwcall', title: 'Mettilo nel nuovo QSO', onclick: () => qso.pick(w) }, w);
    if (RST.test(w)) return h('button', { class: 'cwrst', title: 'Mettilo come rapporto ricevuto', onclick: () => qso.put('rstR', w.replace(/N/g, '9')) }, w);
    return w;
  };
  const body = s => s.trim().split(/\s+/).flatMap((w, i) => [i ? ' ' : null, word(w)]).filter(Boolean);
  const atEnd = () => read.scrollHeight - read.scrollTop - read.clientHeight < 30;
  function show(l) {
    let e = lines.get(l.id); const low = atEnd();
    if (!e) {
      const txt = h('span', { class: 'txt' }), tail = h('span', { class: 'tail' }), hh = `${l.time.slice(0, 2)}:${l.time.slice(2, 4)}`;
      e = { txt, tail, el: h('div', { class: 'cwline' + (l.tx ? ' tx' : ''), style: l.tx ? '' : `--c:${COLORS[(l.station.charCodeAt(0) - 65) % COLORS.length]}` }, h('i', null, l.tx ? 'TX' : l.station), h('small', null, hh), h('div', null, txt, tail)) };
      lines.set(l.id, e); read.append(e.el);
      while (lines.size > 400) { const [k, o] = lines.entries().next().value; o.el.remove(); lines.delete(k); }
    }
    e.l = l; e.el.title = l.tx ? `${l.wpm} WPM` : `${l.tone} Hz · ${l.wpm} WPM`; e.txt.replaceChildren(...body(l.text)); drawTail(); if (low) read.scrollTop = read.scrollHeight;
  }
  // in grigio ciò che può ancora cambiare: le ultime lettere lette, oppure quelle ancora da trasmettere
  const pend = h('div', { class: 'cwline' }, h('i'), h('small'), h('div', null, h('span', { class: 'tail' })));
  function drawTail() {
    const last = [...lines.values()].pop(), s = light.tx ? light.rest : grey.checked ? light.tail : '', mine = last && last.l.tx === !!light.tx && (light.tx || light.open), low = atEnd();
    for (const e of lines.values()) if ((e !== last || !mine) && e.tail.textContent) e.tail.textContent = '';
    if (mine) { last.tail.textContent = s; pend.remove(); }
    else if (s.trim()) { pend.className = 'cwline' + (light.tx ? ' tx' : ''); pend.firstChild.textContent = light.tx ? 'TX' : '·'; pend.querySelector('.tail').textContent = s; read.append(pend); } else pend.remove();
    empty.classList.toggle('hidden', lines.size > 0 || !!s.trim()); if (low) read.scrollTop = read.scrollHeight;
  }
  const text = () => [...lines.values()].map(({ l }) => `${l.time.slice(0, 2)}:${l.time.slice(2, 4)}Z ${l.mhz ? l.mhz.toFixed(3) + ' ' : ''}[${l.tx ? 'TX' : l.station}] ${l.text.trim()}`).join('\r\n');
  const some = f => () => lines.size ? f() : toast('Non c\'è ancora nessun testo', 'warn');
  const copy = h('button', { class: 'small', onclick: some(async () => { try { await navigator.clipboard.writeText(text()); toast('Testo copiato', 'ok'); } catch (e) { toast(e.message, 'error'); } }) }, 'Copia');
  const wipe = h('button', { class: 'small', onclick: async () => { try { load(await call('cw.clear')); } catch (e) { toast(e.message, 'error'); } } }, 'Cancella');
  const save = h('button', { class: 'small', onclick: some(() => { const d = new Date().toISOString(); download(`CW_${d.slice(0, 10)}_${d.slice(11, 16).replace(':', '')}.txt`, text() + '\r\n'); }) }, 'Salva…');
  const tone = hz => call('cw.tone', { hz }).then(update).catch(e => toast(e.message, 'error'));
  const auto = h('button', { class: 'small', title: 'Torna a seguire la nota più forte', onclick: () => tone(0) }, 'Nota automatica');

  // tasto ricevuto, come una traccia: alto quando c'è il segno
  const cv = h('canvas', { class: 'cwtrace' }), KEEP = 600;
  function drawTrace() {
    const r = devicePixelRatio || 1, w = cv.clientWidth, k = cv.clientHeight, g = cv.getContext('2d'); if (!w) return; if (cv.width !== Math.round(w * r)) { cv.width = Math.round(w * r); cv.height = Math.round(k * r); }
    g.setTransform(r, 0, 0, r, 0, 0); g.clearRect(0, 0, w, k); g.strokeStyle = '#7ddc3c'; g.lineWidth = 1.5; g.beginPath(); const s = trace.padStart(KEEP, '0'); let y = k - 3; g.moveTo(0, y);
    for (let i = 0; i < KEEP; i++) { const n = s[i] === '1' ? 3 : k - 3, x = i / KEEP * w; if (n !== y) { g.lineTo(x, y); g.lineTo(x, n); y = n; } } g.lineTo(w, y); g.stroke();
  }

  // ---------- trasmissione ----------
  const inp = h('input', { class: 'mono cwin', placeholder: 'Scrivi il testo da trasmettere, Invio = trasmetti', spellcheck: 'false', autocomplete: 'off', maxlength: '500', onkeydown: e => { if (e.key === 'Enter') { e.preventDefault(); if (inp.value.trim()) send(inp.value, true); } } });
  const wpm = h('input', { type: 'number', class: 'mono', min: '5', max: '60', title: 'Velocità di trasmissione, in parole al minuto', onchange: () => change({ wpm: Math.max(5, Math.min(60, Math.round(+wpm.value) || 25)) }) });
  const go = h('button', { class: 'cwgo', onclick: () => light.tx ? halt() : inp.value.trim() ? send(inp.value, true) : inp.focus() });
  const cwBtn = h('button', { class: 'small hidden', onclick: () => toCw() }, 'Metti la radio in CW'), grey = h('input', { type: 'checkbox', onchange: () => { change({ grey: grey.checked }); drawTail(); } }); grey.checked = set.grey !== false;
  const foot = h('span', { class: 'muted' });
  const change = async a => { try { load(await call('cw.set', a), true); } catch (e) { toast(e.message, 'error', 6000); } };
  const halt = () => call('cw.stop').then(update).catch(e => toast(e.message, 'error', 8000));
  async function send(s, typed) {
    if (!light.ready) { toast('Configura prima il tasto CW: porta COM e linea', 'warn'); setup(); return; }
    const q = qso.get(), v = { MYCALL: own(), CALL: q.call, RST: q.rst || '599', NAME: q.name, MYNAME: S.settings.myName, MYQTH: S.settings.myCity, MYGRID: S.settings.grid, ...(inContest() ? contest.vars(true) : {}) };
    const names = { MYCALL: 'il tuo nominativo', CALL: 'il nominativo del corrispondente', NAME: 'il nome del corrispondente', MYNAME: 'il tuo nome', MYQTH: 'la tua città', MYGRID: 'il tuo locatore', NR: 'il numero progressivo: attiva il contest', EXCH: 'lo scambio fisso del contest' };
    let miss = ''; s = s.replace(/\{(\w+)\}/g, (m, k) => { k = k.toUpperCase(); if (!v[k]) { miss ||= names[k] || m; return ''; } return v[k]; });
    if (miss) { toast(`Per questo testo manca ${miss}`, 'warn', 6000); return; }
    try { update(await call('cw.send', { text: s })); if (typed) inp.value = ''; } catch (e) { toast(e.message, 'error', 6000); }
  }
  const mac = h('div', { class: 'cwmac' }); let macKey = '';
  // in fonia i tasti F mandano i messaggi vocali registrati, in CW i testi
  const play = async i => { try { voice = await call('voice.play', { slot: i + 1 }); drawMacros(); } catch (e) { toast(e.message, 'error', 6000); } };
  const stopVoice = () => call('voice.stop').then(v => { voice = v; drawMacros(); }).catch(e => toast(e.message, 'error'));
  const press = i => phone() ? (voice.playing === i + 1 ? stopVoice() : play(i)) : send(macros()[i][1]);
  function drawMacros() {
    const ph = phone(), k = [ph, inContest(), voice.playing, JSON.stringify(voice.slots.map(x => x.has)), JSON.stringify(ph ? voice.settings : macros())].join('|'); if (k === macKey) return; macKey = k;
    mac.classList.toggle('voice', ph);
    mac.replaceChildren(...(ph ? VNAMES.map((_, i) => { const sl = voice.slots[i] || {}; return h('button', { class: (sl.has ? '' : 'empty') + (voice.playing === i + 1 ? ' on' : ''), title: sl.has ? `Messaggio vocale, ${sl.seconds} s: clic per trasmetterlo, di nuovo per fermarlo` : 'Messaggio non registrato: preparalo con 🎙', onclick: () => press(i) }, h('small', null, 'F' + (i + 1)), h('span', null, vname(i))); })
      : macros().map(([n, s], i) => h('button', { title: s, onclick: () => press(i) }, h('small', null, 'F' + (i + 1)), h('span', null, n)))));
  }
  const keys = e => {
    if (e.key === 'Escape' && light.tx) { e.preventDefault(); e.stopPropagation(); halt(); return; }
    if (e.key === 'Escape' && voice.on) { e.preventDefault(); e.stopPropagation(); stopVoice(); return; }
    if (!document.getElementById('modal').classList.contains('hidden')) return;
    const m = /^F(\d+)$/.exec(e.key); if (!m || +m[1] > 12 || e.ctrlKey || e.altKey || e.shiftKey || e.metaKey) return;
    e.preventDefault(); if (!e.repeat) press(m[1] - 1);
  };
  document.addEventListener('keydown', keys, true);

  async function setup() {
    let o, d, r; try { [o, d, r] = await Promise.all([call('cw.options'), call('rx.devices'), call('rx.status')]); } catch (e) { toast(e.message, 'error'); return; }
    const ports = [...new Set([...o.ports, set.port].filter(Boolean))], port = select([['', ports.length ? 'Scegli…' : 'Nessuna porta COM'], ...ports.map(p => [p, p + (p === o.rigPort ? ' (CAT)' : '')])], set.port || '');
    const key = select([['rts', 'Linea RTS'], ['dtr', 'Linea DTR']], set.key), ptt = select([['dtr', 'Linea DTR'], ['rts', 'Linea RTS'], ['cat', 'CAT della radio'], ['none', 'Nessuno: break-in della radio']], set.ptt);
    const num = (v, a, b) => h('input', { type: 'number', class: 'mono', min: a, max: b, step: '10', value: v }), lead = num(set.lead, 0, 500), lo = num(set.fmin, 150, 2500), hi = num(set.fmax, 250, 3000);
    const engine = select([['ai', 'AI: rete neurale (consigliato)'], ['classic', 'Classico']], set.engine === 'classic' ? 'classic' : 'ai');
    const recOn = h('input', { type: 'checkbox' }); recOn.checked = !(S.settings.rec && S.settings.rec.on === false);
    const cont = inContest(), base = cont ? CMACROS : MACROS;
    const dev = select([['', 'Ingresso predefinito di Windows'], ...d.devices.map(x => [x.id, (x.output ? '🔊 ' : '') + x.name])], r.device), chan = select([['left', 'Sinistro'], ['right', 'Destro'], ['both', 'Entrambi']], r.channel);
    if (r.device && !d.devices.some(x => x.id === r.device)) { dev.append(h('option', { value: r.device }, 'Dispositivo scelto (non collegato)')); dev.value = r.device; }
    const rows = macros().map(([n, s], i) => [h('input', { value: n, maxlength: '14' }), h('input', { class: 'mono', value: s, maxlength: '300' }), i]);
    const texts = () => rows.map(([n, s, i]) => [n.value.trim() || base[i][0], s.value.trim() || base[i][1]]);
    const ok = async () => {
      if (ptt.value === key.value) { toast('Tasto e PTT non possono usare la stessa linea', 'warn'); return; }
      try {
        load(await call('cw.set', { port: port.value, key: key.value, ptt: ptt.value, lead: +lead.value || 0, fmin: +lo.value || 300, fmax: +hi.value || 1100, engine: engine.value, ...(cont ? {} : { macros: texts() }) }), true);
        if (cont) { const c = await call('contest.set', { macros: texts() }); S.settings.contest = c.settings; contest.refresh(); }
        S.settings.rec = await call('rec.set', { on: recOn.checked }); macKey = ''; drawMacros();
        if (dev.value !== r.device || chan.value !== r.channel) await call('rx.set', { device: dev.value, channel: chan.value });
        closeModal(); toast('Impostazioni CW salvate', 'ok');
      } catch (e) { toast(e.message, 'error', 6000); }
    };
    openModal(h('div', { class: 'dialog' }, h('header', null, 'Impostazioni CW'), h('div', { class: 'body' }, h('div', { style: 'grid-column:1/-1;flex:1;min-width:0' },
      h('div', { class: 'form' }, field('Porta COM del tasto', port, 'c3'), field('Tasto', key, 'c3'), field('PTT', ptt, 'c4'), field('Anticipo PTT (ms)', lead, 'c2'),
        field('Ingresso audio', dev, 'c6'), field('Canale', chan, 'c2'), field('Nota da (Hz)', lo, 'c2'), field('Nota a (Hz)', hi, 'c2'), field('Motore di lettura', engine, 'c6')),
      h('label', { class: 'chk', style: 'margin:10px 0 0' }, recOn, 'Registra l\'audio dei QSO in fonia e in CW e collegalo alla riga del log'),
      h('div', { class: 'hint', style: 'margin:10px 0' }, 'La FT-710 crea due porte COM sul cavo USB: il CAT usa quella «Enhanced», per il tasto scegli la «Standard». Nel menu CW della radio la voce PC KEYING deve indicare la stessa linea del tasto. L\'ingresso audio è lo stesso della scheda FT8-FT4-FT2.'),
      h('h3', { style: 'margin:14px 0 6px' }, cont ? 'Testi F1-F12 del contest' : 'Testi F1-F12'),
      h('div', { class: 'cwedit' }, ...rows.flatMap(([n, s, i]) => [h('b', { class: 'mono' }, 'F' + (i + 1)), n, s])),
      h('div', { class: 'hint', style: 'margin-top:8px' }, 'Nei testi {MYCALL} {CALL} {RST} {NAME} {MYNAME} {MYQTH} {MYGRID} prendono i valori dal nuovo QSO e dalle impostazioni, {NR} e {EXCH} dal contest; <SK> <AR> <BT> <KN> <AS> sono i segnali di procedura. Con il contest attivo i tasti F usano i testi del contest.'))),
    h('footer', null, h('button', { onclick: closeModal }, t('Annulla')), h('button', { class: 'primary', onclick: ok }, t('Salva')))));
  }

  // ---------- stato ----------
  function load(r, only) {
    set = S.settings.cw = r.settings; if (!only) { lines.clear(); read.replaceChildren(); }
    update(r.light); if (!only) for (const l of r.lines) show(l);
    if (document.activeElement !== wpm) wpm.value = set.wpm; grey.checked = set.grey !== false; scope.set({ band: [set.fmin, set.fmax] }); drawMacros(); draw();
  }
  function update(l) {
    light = l; if (l.key) { trace = (trace + l.key).slice(-KEEP); drawTrace(); }
    if (l.tx !== wasTx) { wasTx = l.tx; trace = ''; drawTrace(); } draw(); drawTail();
  }
  function draw() {
    const l = light; scope.set({ tone: l.on && l.tone ? l.tone : 0, hold: l.hold });
    info.textContent = l.tx ? `TX ${l.txWpm} WPM` : l.on && l.tone ? [`${l.tone} Hz`, l.signal && `${l.wpm} WPM`, l.snr != null && `SNR ${l.snr} dB`].filter(Boolean).join(' · ') : '';
    auto.classList.toggle('hidden', !l.hold); cwBtn.classList.toggle('hidden', inCw() !== false);
    empty.textContent = l.on ? 'In ascolto: il testo compare qui appena arriva un segnale CW. Con un clic sul waterfall scegli tu la nota.' : 'Avvia la ricezione per leggere il CW.';
    go.textContent = l.tx ? 'Ferma' : 'Trasmetti'; go.classList.toggle('on', !!l.tx); panel.classList.toggle('air', !!l.tx || voice.on); drawMacros();
    foot.textContent = !set.port ? 'Tasto CW da configurare' : `Tasto ${(set.key || '').toUpperCase()} su ${set.port} · PTT ${{ cat: 'CAT', none: 'break-in' }[set.ptt] || (set.ptt || '').toUpperCase()} · Esc ferma la trasmissione`;
  }
  const panel = h('section', { class: 'rpanel cwp' }, h('header', null, h('b', null, 'Lettura CW'), info, auto, copy, wipe, save), cv, h('div', { class: 'cwbox' }, read, empty),
    h('div', { class: 'cwtx' }, h('span', { class: 'lab' }, 'TX'), inp, h('label', { class: 'lab' }, 'WPM', wpm), go, h('button', { title: 'Messaggi vocali per la fonia: registra, ascolta, importa', onclick: () => voiceSetup(v => { voice = v; macKey = ''; drawMacros(); }) }, '🎙'), h('button', { title: 'Tasto, ingresso audio, registrazione dei QSO e testi F1-F12', onclick: setup }, '☰')), mac,
    h('div', { class: 'cwfoot' }, h('label', { class: 'chk' }, grey, 'Mostra in grigio ciò che può ancora cambiare'), cwBtn, foot));
  const offV = [on('voice', v => { voice = v; draw(); }), on('contest', () => { macKey = ''; drawMacros(); })];
  call('voice.status').then(v => { voice = v; draw(); }).catch(() => {});
  const off = on('cw', e => { if (e.line) { light = e.light; show(e.line); } update(e.light); }), ro = new ResizeObserver(() => { drawTrace(); fit(); }); ro.observe(cv);
  // la lettura prende lo spazio che resta, così tasti e testi pronti si vedono senza scorrere
  function fit() {
    const g = panel.closest('.rgrid'); if (!g || panel.closest('.qcell')) return; const top = panel.getBoundingClientRect().top - g.getBoundingClientRect().top + g.scrollTop, k = Math.max(96, Math.min(460, Math.floor(g.clientHeight - top - (panel.offsetHeight - read.offsetHeight) - 10)));
    if (Math.abs(k - read.offsetHeight) > 1) { const low = atEnd(); read.style.height = k + 'px'; if (low) read.scrollTop = read.scrollHeight; }
  }
  setTimeout(() => { const g = panel.closest('.rgrid'); if (g && !panel.closest('.qcell')) { ro.observe(g); ro.observe(panel.previousSibling); ro.observe(mac); ro.observe(panel.lastChild); } fit(); });
  scope.el.addEventListener('click', e => { const hz = Math.round(scope.hz(e.clientX)); if (hz >= 150 && hz <= 3000) tone(hz); }); scope.el.style.cursor = 'crosshair'; scope.el.title = 'Clic: legge la nota in quel punto';
  drawMacros(); draw(); call('cw.on').then(r => load(r)).catch(e => toast(e.message, 'error'));
  return { el: panel, draw, close() { off(); offV.forEach(f => f()); if (voice.on) stopVoice(); ro.disconnect(); document.removeEventListener('keydown', keys, true); if (light.tx) halt(); } };
}
