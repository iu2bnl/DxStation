import { S, store, call, on, h, t, toast, nav, openModal, closeModal, field, select } from './core.js';
import { callStation } from './callstation.js';

// Trasmissione interna: pannello nella pagina Ricevitore e finestra di configurazione.
const STEP = { 1: 'Locatore', 2: 'Rapporto', 3: 'R + rapporto', 4: 'RR73', 5: '73', 6: 'CQ' };
const run = async (cmd, args) => { try { S.tx = await call(cmd, args); document.dispatchEvent(new CustomEvent('tx-changed')); return true; } catch (e) { toast(e.message, 'error', 7000); return false; } };
export const stopTx = () => run('tx.stop');
export const setTx = a => run('tx.set', a);

/** Comandi di trasmissione. freeHz() propone una frequenza libera guardando il waterfall. */
export function txPanel(freeHz) {
  const btn = (label, title, onclick, cls = '') => h('button', { class: cls, title, onclick }, label);
  const enable = btn('Abilita TX', 'Trasmette il messaggio scelto, oppure il CQ se non c\'è una stazione', () => !S.tx.ready ? configureTx() : S.tx.armed ? stopTx() : run('tx.step', { step: !S.tx.dx ? 6 : [1, 2, 3, 4, 5].includes(S.tx.step) ? S.tx.step : pick }), 'enable');
  const cq = btn('Chiama CQ', 'Trasmette CQ nei tuoi intervalli', () => S.tx.ready ? run('tx.cq') : configureTx());
  const stop = btn('Ferma TX', 'Ferma subito la trasmissione (Esc)', stopTx, 'txstop');
  const tune = btn('Accorda', '', () => S.tx.ready ? run('tx.tune') : configureTx());
  const log = btn('Registra QSO', 'Apre il QSO con la stazione scelta, già compilato', () => { const x = S.tx; if (!x.dx) { toast('Scegli prima una stazione', 'warn'); return; } nav('entry', { call: x.dx, grid: x.dxGrid, ...where(), rstS: sign(x.report), rstR: x.rcvd }); });
  const erase = btn('Cancella', 'Svuota «Frequenza RX»', () => { erasedAt = Date.now(); run('tx.clear'); });
  const clear = btn('Azzera DX', 'Ferma la trasmissione e dimentica la stazione', () => run('tx.clearDx'));
  const cfg = btn('Configura…', 'Uscita audio, PTT, anticipo', configureTx);

  const call_ = h('input', { class: 'mono dxcall', maxlength: '11', placeholder: 'DX Call', spellcheck: 'false' }), grid = h('input', { class: 'mono', maxlength: '6', placeholder: 'DX Grid', spellcheck: 'false' });
  const rep = h('input', { class: 'mono', type: 'number', min: '-30', max: '49', value: '-10' });
  const gen = () => run('tx.prepare', { call: call_.value, grid: grid.value, report: Math.round(+rep.value) || 0 });
  for (const el of [call_, grid]) el.addEventListener('keydown', e => { if (e.key === 'Enter') gen(); });
  rep.addEventListener('change', () => { if (S.tx.dx) gen(); });

  const num = (key, title) => { const el = h('input', { class: 'mono', type: 'number', min: '200', max: key === 'freq' ? '3000' : '3500', step: '10', title, onchange: () => setTx({ [key]: Math.round(+el.value) || 1500 }) }); return el; };
  const freq = num('freq', 'Frequenza audio di trasmissione: si sceglie anche con un clic sul waterfall'), rxf = num('rxFreq', 'Frequenza audio seguita in «Frequenza RX»: Ctrl+clic sul waterfall');
  const free = btn('Libera', 'Sceglie una frequenza libera guardando il waterfall', () => { const f = freeHz(); f ? setTx({ freq: f }) : toast('Serve qualche secondo di ricezione per cercare una frequenza libera', 'warn'); }, 'small');
  const up = btn('▲', 'Porta la TX sulla frequenza RX', () => setTx({ freq: S.tx.rxFreq }), 'small'), down = btn('▼', 'Porta la RX sulla frequenza TX', () => setTx({ rxFreq: S.tx.freq }), 'small');
  const chk = (key, label, title) => { const i = h('input', { type: 'checkbox', onchange: () => setTx({ [key]: i.checked }) }); checks.push([key, i]); return h('label', { class: 'chk', title }, i, label); };
  const checks = [];
  const dir = h('input', { class: 'mono', style: 'width:64px', maxlength: '4', placeholder: 'DX…', title: 'CQ mirato: DX, EU, POTA… (facoltativo)', onchange: () => setTx({ cqDir: dir.value.trim().toUpperCase() }) });
  const level = h('input', { type: 'range', min: '0', max: '100', title: 'Livello audio di trasmissione', oninput: () => { pct.textContent = level.value + '%'; setTx({ level: +level.value }); } });
  const auto = h('button', { class: 'small', onclick: () => setTx({ auto: !S.tx.settings.auto }) }, 'Auto');
  const pct = h('span', { class: 'mono muted' });
  // chiamata automatica delle stazioni nuove per il log: si ferma da sola se non si usa il PC
  const hunt = h('button', { class: 'small hunt', onclick: () => S.tx.ready ? run('auto.set', { on: !(S.tx.autoCall || {}).on }) : configureTx() }, 'Chiamata automatica');
  const idle = h('input', { class: 'mono', type: 'number', min: '1', max: '120', style: 'width:58px', title: 'Minuti senza usare il PC dopo i quali la chiamata automatica e la trasmissione si fermano',
    onchange: () => setTx({ autoIdle: Math.min(120, Math.max(1, Math.round(+idle.value) || 10)) }) });
  const huntInfo = h('span', { class: 'muted huntinfo' });
  // parte del nominativo: solo le stazioni che la contengono (per esempio WWA), anche già collegate ma non su questa banda negli ultimi 32 giorni
  const match = h('input', { class: 'mono', style: 'width:70px;text-transform:uppercase', placeholder: 'es. WWA', maxlength: '12',
    title: 'Chiama solo le stazioni in CQ il cui nominativo contiene questo testo (per esempio WWA), una alla volta: anche se già a log, purché non collegate su questa banda negli ultimi 32 giorni. Vuoto: filtro spento',
    onchange: () => { const v = match.value.trim().toUpperCase().replace(/[^A-Z0-9/]/g, ''); setTx({ autoMatch: v, ...v ? {} : { autoMatchOn: false } }); } });
  // casella del filtro: accesa, contano solo i nominativi con il testo (le tre ricerche si spengono da sole)
  const matchOn = h('input', { type: 'checkbox', title: match.title, onchange: () => {
    const v = match.value.trim().toUpperCase().replace(/[^A-Z0-9/]/g, '');
    if (matchOn.checked && !v) { matchOn.checked = false; match.focus(); toast('Scrivi prima la parte del nominativo, per esempio WWA', 'warn'); return; }
    setTx({ autoMatchOn: matchOn.checked, autoMatch: v });
  } });
  // «CQ» esclude le tre ricerche: la chiamata automatica fa solo CQ quando nessuna delle tre è spuntata
  const cqOnly = h('input', { type: 'checkbox', onchange: () => setTx(cqOnly.checked ? { autoDxcc: false, autoBand: false, autoGrid: false, autoMatchOn: false } : { autoDxcc: true, autoBand: true }) });
  // DXpedition (solo FT8): Hound chiama il Fox; Fox fa fino a 5 QSO insieme
  const dxMode = select([['', 'Normale'], ['hound', 'Hound'], ['fox', 'Fox']], '', { onchange: e => setTx({ dxMode: e.target.value }) });
  dxMode.title = 'Modo DXpedition (solo FT8). Hound: chiami una DXpedition che lavora in Fox/Hound. Fox: sei tu la DXpedition e fai fino a 5 QSO insieme';
  const streams = h('input', { class: 'mono', type: 'number', min: '1', max: '5', style: 'width:48px', title: 'Messaggi trasmessi insieme (1-5): la potenza si divide fra loro', onchange: () => setTx({ foxStreams: Math.min(5, Math.max(1, Math.round(+streams.value) || 5)) }) });
  const foxFreq = h('input', { class: 'mono', type: 'number', min: '200', max: '2700', step: '10', style: 'width:64px', title: 'Frequenza audio del primo messaggio del Fox; gli altri seguono a 60 Hz', onchange: () => setTx({ foxFreq: Math.round(+foxFreq.value) || 300 }) });
  const foxOpts = h('span', { class: 'foxopts' }, h('label', null, 'Messaggi', streams), h('label', null, 'da', foxFreq, 'Hz'), chk('foxAuto', 'Coda automatica', 'Mette in coda da solo chi chiama; se no scegli tu con un doppio clic'));
  const superfox = chk('superfox', 'SuperFox', 'Il Fox trasmette in SuperFox: un solo segnale largo 1,5 kHz da 750 Hz. Chiami dove vuoi e non cambi frequenza');
  const dxInfo = h('span', { class: 'muted' });
  const foxList = h('div', { class: 'foxlist' });
  const state = h('div', { class: 'txstate' }), msgs = h('div', { class: 'txmsgs' });
  let pick = 1, lastDx = null;
  const el = h('div', { class: 'txpanel' },
    state,
    h('div', { class: 'txgrid' },
      h('div', { class: 'txbtns' }, enable, stop, cq, tune, log, erase, clear, cfg),
      h('div', { class: 'txright' },
        h('div', { class: 'txrow dx' }, call_, grid, h('label', null, 'Rapporto', rep), btn('Genera', 'Prepara i messaggi per questa stazione, senza trasmettere', gen)),
        msgs,
        h('div', { class: 'txrow' }, h('label', null, 'CQ', dir), chk('rrr', 'RRR', 'Conferma con RRR invece che con RR73'), chk('skipTx1', 'Salta Tx1', 'Rispondi a un CQ direttamente con il rapporto'),
          chk('answer', 'Risposta automatica', 'Durante il CQ rispondi da solo alla prima stazione che chiama'), chk('ansB4', 'Anche già collegati', 'La risposta automatica vale anche per le stazioni già collegate su questa banda')),
        h('div', { class: 'txrow huntrow' }, hunt, chk('autoDxcc', 'Nuovo paese', 'Chiama le stazioni in CQ di paesi mai collegati'), chk('autoBand', 'Nuova banda', 'Chiama le stazioni in CQ di paesi mai collegati su questa banda'),
          chk('autoGrid', 'Nuovo loc.', 'Chiama le stazioni in CQ con un locatore mai collegato'),
          h('label', { class: 'chk', title: 'La chiamata automatica fa solo CQ col tuo nominativo, risponde da sola a chi chiama e dopo il QSO riprende il CQ' }, cqOnly, 'CQ'),
          h('label', { class: 'chk', title: match.title }, matchOn, 'Nominativo con'), match,
          h('label', { title: idle.title }, 'Ferma dopo', idle, 'min senza usare il PC'), huntInfo))),
    h('div', { class: 'txrow txfreq' }, h('label', null, 'TX', freq), up, down, h('label', null, 'RX', rxf), free, chk('hold', 'Blocca TX', 'Non spostare la frequenza di trasmissione quando chiami una stazione (split)'),
      h('label', { class: 'pwr' }, 'Pwr', level, pct), auto),
    h('div', { class: 'txrow dxrow' }, h('label', null, 'DXpedition', dxMode), superfox, foxOpts, dxInfo),
    foxList);

  const FOXSTATE = { calling: 'chiama', queued: 'in coda', reported: 'rapporto mandato', rogered: 'RR73 in partenza', done: 'a log' };
  function drawFox(x) {
    const f = x.fox; foxList.hidden = !f;
    if (!f) return;
    put(streams, f.streams); put(foxFreq, f.freq);
    const rows = f.hounds.map(hd => h('tr', { class: 'fox-' + hd.state, title: hd.state === 'calling' ? 'Doppio clic: mettilo in coda' : hd.state === 'queued' || hd.state === 'reported' ? 'Doppio clic: toglilo dalla coda' : '',
      ondblclick: () => ['calling', 'queued', 'reported'].includes(hd.state) && run('tx.foxQueue', { call: hd.call, on: hd.state === 'calling' }) },
      h('td', { class: 'mono' }, hd.call), h('td', { class: 'mono' }, hd.grid), h('td', { class: 'mono' }, String(hd.snr)), h('td', { class: 'mono' }, String(hd.df)),
      h('td', null, FOXSTATE[hd.state] + (hd.state === 'reported' && hd.tries > 1 ? ` (${hd.tries})` : '')), h('td', { class: 'mono' }, hd.sent ? `${hd.sent} / ${hd.rcvd || '…'}` : '')));
    foxList.replaceChildren(h('table', { class: 'simple' }, h('thead', null, h('tr', null, ...['Hound', 'Loc.', 'dB', 'Hz', 'Stato', 'Rapporti'].map(c => h('th', null, c)))),
      h('tbody', null, ...(rows.length ? rows : [h('tr', null, h('td', { colspan: '6', class: 'muted' }, 'Nessuna Hound ha ancora chiamato'))]))));
  }

  const put = (i, v) => { if (document.activeElement !== i) i.value = v; };
  function draw() {
    const x = S.tx; if (!x) return;
    const s = x.settings;
    el.classList.toggle('onair', x.on);
    enable.classList.toggle('on', x.armed); enable.textContent = x.armed ? 'TX abilitata' : 'Abilita TX';
    stop.disabled = !x.armed && !x.on; cq.disabled = (x.armed && (x.step === 6 || x.dxMode === 'fox')) || x.dxMode === 'hound'; clear.disabled = !x.dx; log.disabled = !x.dx;
    put(freq, x.freq); put(rxf, x.rxFreq); put(dir, s.cqDir); if (document.activeElement !== level) { level.value = x.level; pct.textContent = x.level + '%'; }
    for (const [k, i] of checks) i.checked = s[k];
    const dm = x.dxMode || '';
    if (document.activeElement !== dxMode) dxMode.value = s.dxMode || '';
    foxOpts.hidden = dm !== 'fox'; superfox.hidden = s.dxMode !== 'hound';
    dxInfo.textContent = s.dxMode && !dm ? 'solo in FT8' : dm === 'hound' ? (s.superfox ? 'doppio clic sul Fox per chiamarlo; con SuperFox non cambi frequenza' : 'doppio clic sul Fox per chiamarlo; chiami sopra 1000 Hz') : dm === 'fox' ? 'Avvia Fox per partire; trasmetti nel primo intervallo' : '';
    cq.textContent = dm === 'fox' ? 'Avvia Fox' : 'Chiama CQ'; cq.title = dm === 'fox' ? 'Avvia il Fox: CQ e QSO con le Hound in coda, nel primo intervallo' : dm === 'hound' ? 'In modo Hound non si chiama CQ' : 'Trasmette CQ nei tuoi intervalli';
    hunt.disabled = !!dm;
    drawFox(x);
    const ac = x.autoCall || {}; put(idle, s.autoIdle || 10); put(match, s.autoMatch || ''); const mOn = !!(s.autoMatchOn && s.autoMatch); matchOn.checked = mOn;
    for (const [k, i] of checks) if (['autoDxcc', 'autoBand', 'autoGrid'].includes(k)) { i.disabled = mOn; i.parentNode.classList.toggle('off', mOn); i.parentNode.title = mOn ? 'Spenta: con «Nominativo con» si chiamano solo quei nominativi' : i.parentNode.dataset.t || (i.parentNode.dataset.t = i.parentNode.title, i.parentNode.title); }
    hunt.classList.toggle('active', !!ac.on); hunt.textContent = ac.on ? 'Chiamata automatica: attiva' : 'Chiamata automatica';
    const cqMode = !mOn && !s.autoDxcc && !s.autoBand && !s.autoGrid; cqOnly.checked = cqMode;
    hunt.title = ac.on ? 'Clic per spegnerla (anche Ferma TX ed Esc la spengono)' : mOn ? `Chiama da sola, una alla volta, le stazioni in CQ con «${s.autoMatch}» nel nominativo (anche già a log, non su questa banda negli ultimi 32 giorni) e fa il QSO; tu resti al PC` : cqMode ? 'Solo CQ: fa CQ col tuo nominativo, risponde da sola a chi chiama e dopo il QSO riprende il CQ; tu resti al PC' : 'Chiama da sola le stazioni in CQ nuove per il log e fa il QSO; tu resti al PC';
    huntInfo.textContent = !ac.on ? '' : (ac.cq ? (ac.target ? `QSO con ${ac.target}` : 'solo CQ col tuo nominativo') : ac.target ? `chiama ${ac.target}` : ac.match ? `cerca stazioni con ${ac.match}` : 'cerca stazioni nuove') + (ac.idleLeft <= 120 ? ` · si ferma tra ${ac.idleLeft} s se non usi il PC` : '');
    auto.classList.toggle('active', !!s.auto); auto.classList.toggle('warn', !!s.auto && ['limit', 'swr', 'none'].includes(x.autoState));
    auto.title = !s.auto ? 'A ogni trasmissione regola da solo il livello: potenza piena con l\'ALC al minimo' : { ok: 'Automatico: potenza piena, ALC al minimo', up: 'Automatico: sta alzando il livello', down: 'Automatico: sta abbassando il livello per togliere l\'ALC', limit: 'Automatico: la potenza non arriva a quella impostata. Controlla il volume di Windows dell\'uscita verso la radio e il livello audio nel menu della radio', swr: 'Automatico: ROS alto, il livello non viene alzato', none: 'Automatico fermo: la radio non fornisce potenza e ALC via CAT' }[x.autoState] || 'Automatico: regola alla prossima trasmissione';
    if (x.dx !== lastDx) { if (x.dx || lastDx) { call_.value = x.dx; grid.value = x.dxGrid; } if (x.dx !== lastDx) pick = 1; lastDx = x.dx; }
    if (x.dx) { put(rep, x.report); if (x.dxGrid) put(grid, x.dxGrid); }
    tune.title = `Trasmette un tono fisso per ${s.tuneSecs} secondi${s.auto ? '' : ': regola il livello finché l\'ALC della radio resta a zero'}`;
    tune.classList.toggle('active', x.tuning);
    state.className = 'txstate' + (x.on ? ' on' : x.armed ? ' armed' : '');
    state.textContent = !x.ready ? 'Trasmissione non configurata' : x.tuning ? 'IN TRASMISSIONE · tono di accordo' : x.on ? 'IN TRASMISSIONE · ' + x.onAir
      : x.armed && x.dxMode === 'fox' ? `Fox attivo · ${(x.fox?.hounds || []).filter(q => ['reported', 'rogered'].includes(q.state)).length} QSO in corso, ${(x.fox?.hounds || []).filter(q => q.state === 'queued').length} in coda`
      : x.armed ? (x.step === 6 ? 'CQ in corso, in ascolto' : `QSO con ${x.dx}, in ascolto`) : x.dx ? `Fermo · stazione scelta ${x.dx}` : 'Fermo · doppio clic su un messaggio per chiamare';
    msgs.replaceChildren(...[1, 2, 3, 4, 5, 6].map(n => { const m = x.messages.find(m => m.step === n); return h('button', { class: x.armed && n === x.step ? 'active' : '', disabled: !m, title: 'Trasmetti questo messaggio nel prossimo intervallo', onclick: () => { pick = n; S.tx.ready ? run('tx.step', { step: n }) : configureTx(); } }, h('span', { class: 'mono' }, m ? m.text : ''), h('small', null, STEP[n]), h('b', null, 'Tx ' + n)); }));
  }
  const off = on('tx', draw); document.addEventListener('tx-changed', draw); draw();
  return { el, draw, close: () => { off(); document.removeEventListener('tx-changed', draw); } };
}

const sign = n => (n < 0 ? '-' : '+') + String(Math.abs(n)).padStart(2, '0');
const where = () => ({ band: S.own.band, mode: S.own.mode, freq: (S.own.dialMHz + S.tx.freq / 1e6).toFixed(4) });

/** «Frequenza RX»: quello che trasmetti, quello che è per te e ciò che arriva sulla frequenza RX. */
let erasedAt = 0;
export function rxPane() {
  const list = h('div', { class: 'vscroll declist rxpane' });
  // il mio nominativo spicca dentro il messaggio, anche con /P o fra < >
  const mark = (text, me) => !me ? text : text.split(' ').map((x, i) => [i ? ' ' : '', x.replace(/[<>;]/g, '').split('/').includes(me) || x.replace(/[<>;]/g, '') === me ? h('mark', { class: 'mycall' }, x) : x]);
  const el = h('section', { class: 'rxcol' }, h('header', null, 'Frequenza RX', h('span', { class: 'muted mono' })), list); const hz = el.querySelector('header span');
  let raf = 0;
  const secs = t => { let s = +t.slice(0, 2) * 3600 + +t.slice(2, 4) * 60 + +t.slice(4, 6); const n = Date.now() / 1000 % 86400; return s > n + 60 ? s - 86400 : s; };
  function draw() {
    raf = 0; const x = S.tx; if (!x) return; hz.textContent = x.rxFreq + ' Hz';
    const me = (S.settings.callsign || '').toUpperCase(), from = erasedAt ? (erasedAt / 1000 % 86400) : -1e9, w = t => t.replace(/[<>]/g, '').replace(/^TU; /, '').split(' '), mine = x => !!me && x != null && (x === me || x.split('/').includes(me)); const forMe = m => { const p = w(m); return mine(p[0]) || (p[1] === 'RR73;' && mine(p[2])); };
    const rows = [...store.decodes.slice(-600).filter(d => (Math.abs(d.df - x.rxFreq) <= 15 || w(d.message).some(mine) || (x.dx && d.call === x.dx))).map(d => ({ ...d, s: secs(d.time) })),
      ...x.lines.filter(l => l.tx).map(l => ({ time: l.time, message: l.text, df: l.df, tx: true, partial: l.partial, s: secs(l.time) }))].filter(r => r.s >= from - 1).sort((a, b) => a.s - b.s).slice(-120);
    const newBottom = (S.settings.ui || {}).newestBottom; if (!newBottom) rows.reverse();
    if (!rows.length) { list.replaceChildren(h('div', { class: 'empty' }, 'Qui compaiono i tuoi messaggi, quelli per te e quelli sulla frequenza RX')); return; }
    list.replaceChildren(...rows.map(r => h('div', { class: 'trow' + (r.tx ? ' tx' : forMe(r.message) ? ' forme' : '') + (r.partial ? ' partial' : ''), title: r.partial ? 'Trasmesso solo in parte' : r.call ? 'Doppio clic: chiama ' + r.call : '', ondblclick: () => r.call && callStation({ id: r.id, call: r.call }) },
      h('span', { class: 'utc' }, `${r.time.slice(0, 2)}:${r.time.slice(2, 4)}:${r.time.slice(4, 6)}`), h('span', null, r.tx ? 'TX' : (r.snr > 0 ? '+' : '') + r.snr), h('span', null, r.tx ? '' : r.dt.toFixed(1)), h('span', null, r.df), h('span', null, mark(r.message, me)), h('span', { class: 'who' }, r.tx ? 'Inviato' : forMe(r.message) ? 'Per me' : ''))));
    if (newBottom) list.scrollTop = list.scrollHeight;
  }
  const go = () => { if (!raf) raf = requestAnimationFrame(draw); };
  const offs = [on('decode', go), on('tx', go)]; document.addEventListener('tx-changed', go); draw();
  return { el, close: () => { offs.forEach(f => f()); document.removeEventListener('tx-changed', go); } };
}

export async function configureTx() {
  let o; try { o = await call('tx.options'); } catch (e) { toast(e.message, 'error'); return; }
  const s = S.tx.settings;
  const dev = select([['', 'Scegli l\'uscita verso la radio…'], ...o.devices.map(d => [d.id, d.name])], s.device);
  if (s.device && !o.devices.some(d => d.id === s.device)) { dev.append(h('option', { value: s.device }, 'Dispositivo scelto (non collegato)')); dev.value = s.device; }
  const ptt = select([['', 'Scegli…'], ['cat', 'CAT della radio'], ['rts', 'Porta COM, linea RTS'], ['dtr', 'Porta COM, linea DTR'], ['vox', 'VOX della radio']], s.ptt, { onchange: draw });
  const ports = [...new Set([...o.ports, s.port].filter(Boolean))];
  const port = select(ports.length ? ports : [['', 'Nessuna porta COM']], s.port || ports[0] || '');
  const delay = h('input', { type: 'number', class: 'mono', min: '0', max: '500', step: '50', value: s.delay }), wd = h('input', { type: 'number', class: 'mono', min: '1', max: '30', value: s.watchdog });
  const ans = h('input', { type: 'checkbox' }); ans.checked = s.answer;
  const out = select([['both', 'Entrambi'], ['left', 'Sinistro'], ['right', 'Destro']], s.out);
  const portF = field('Porta COM', port, 'c4'), hint = h('div', { class: 'hint', style: 'margin-top:10px' });
  function draw() {
    portF.classList.toggle('hidden', !['rts', 'dtr'].includes(ptt.value));
    hint.textContent = ptt.value === 'cat' ? (o.rig ? `Collegata: ${o.rigModel}` : 'La radio non è collegata: attivala in Impostazioni → Radio.') : ptt.value === 'vox' ? 'Attiva il VOX nella radio: andrà in trasmissione quando sente l\'audio.'
      : ['rts', 'dtr'].includes(ptt.value) ? (o.rigPort && o.rigPort === port.value) ? 'È la stessa porta del CAT: viene condivisa.' : 'La porta non deve essere già usata da un altro programma, compreso quello del CAT.' : '';
  }
  const save = async () => {
    if (!dev.value) { toast('Scegli l\'uscita audio verso la radio', 'warn'); return; }
    if (!ptt.value) { toast('Scegli come mandare la radio in trasmissione', 'warn'); return; }
    if (await setTx({ device: dev.value, out: out.value, ptt: ptt.value, port: port.value, delay: +delay.value || 0, watchdog: +wd.value || 6, answer: ans.checked })) { closeModal(); toast('Trasmissione configurata: regola il livello con «Accorda»', 'ok', 6000); }
  };
  port.addEventListener('change', draw); draw();
  openModal(h('div', { class: 'dialog narrow' }, h('header', null, 'Configura la trasmissione'), h('div', { class: 'body' }, h('div', { style: 'grid-column:1/-1;flex:1;min-width:0' },
    h('div', { class: 'form' }, field('Uscita audio verso la radio', dev, 'c8'), field('Canale', out, 'c4'), field('Comando di trasmissione (PTT)', ptt, 'c8'), portF,
      field('Anticipo del PTT sull\'audio (ms)', delay, 'c6'), field('Fermati dopo minuti senza risposta', wd, 'c6'),
      h('label', { class: 'chk c12' }, ans, 'Durante il CQ rispondi da solo alla prima stazione che chiama')), hint,
    h('div', { class: 'note', style: 'margin-top:12px' }, 'Scegli la scheda audio della radio, non gli altoparlanti, e non usarla come uscita predefinita di Windows: i suoni di sistema andrebbero in aria. Resta vicino alla radio mentre trasmetti e fai la prima prova su un carico fittizio o a bassa potenza.'))),
  h('footer', null, h('button', { onclick: closeModal }, t('Annulla')), h('button', { class: 'primary', onclick: save }, t('Salva')))));
}

document.addEventListener('keydown', e => { if (e.key === 'Escape' && S.tx && (S.tx.armed || S.tx.on || (S.tx.autoCall || {}).on)) stopTx(); });

// con la chiamata automatica accesa, mouse e tastiera dicono al programma che l'operatore è al PC
let aliveAt = 0;
const alive = () => { if (!S.tx || !(S.tx.autoCall || {}).on || Date.now() - aliveAt < 15000) return; aliveAt = Date.now(); call('auto.alive').catch(() => { }); };
for (const ev of ['pointerdown', 'pointermove', 'keydown', 'wheel']) addEventListener(ev, alive, { capture: true, passive: true });
