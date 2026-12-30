import { S, call, on, h, t, toast, field, download, openModal, closeModal, select } from './core.js';
import radio from './radio.js';

const MACROS = [
  ['CQ', 'CQ CQ CQ DE {MYCALL} {MYCALL} {MYCALL}\nCQ CQ CQ DE {MYCALL} {MYCALL} {MYCALL} PSE K'], ['ANSWER', '{CALL} {CALL} DE {MYCALL} {MYCALL} {MYCALL} K'],
  ['QSO', '{CALL} DE {MYCALL} GM TNX FER CALL\nUR RST {RST} {RST}\nNAME {MYNAME} {MYNAME} QTH {MYQTH} {MYQTH} LOC {MYGRID}\nHW? {CALL} DE {MYCALL} K'], ['73', '{CALL} DE {MYCALL} TNX FER QSO 73 GL\n{CALL} DE {MYCALL} SK'],
  ['REPEAT', '{CALL} DE {MYCALL} PSE AGN AGN K'], ['RAPPORTO', '{CALL} UR {RST} {RST} TU'], ['CONTEST', '{CALL} 599 {NR} {NR}'], ['TU', 'TU {MYCALL} QRZ'],
  ['MY CALLSIGN', '{MYCALL} {MYCALL}'], ['QRZ', 'QRZ? DE {MYCALL} K'], ['RYRY', 'RYRYRYRYRYRYRYRYRYRY'], ['CIAO', '{CALL} TNX 73 CIAO DE {MYCALL} SK'],
];
const CALL = /^(?:[A-Z0-9]{1,3}\/)?(?:[A-Z]{1,2}|[A-Z]\d|\d[A-Z])\d{1,3}[A-Z]{1,4}(?:\/[A-Z0-9]{1,4})?$/, RST = /^[1-5][1-9N][1-9N]$/;

/** Scheda RTTY: i comandi della radio, il nuovo QSO, la lettura dell'RTTY e la trasmissione da tastiera e con i testi F1-F12. */
export default (view, params) => radio(view, params, rttyPanel, { mode: 'RTTY', spots: ['RTTY', 'DIGI'] });
export { rttyPanel };

function rttyPanel({ scope, qso, mode, toMode }) {
  let light = { on: false, center: 1500, tx: false, rest: '' }, set = S.settings.rtty || {};
  const lines = new Map(), own = () => (S.settings.callsign || '').toUpperCase();
  const macros = () => MACROS.map((m, i) => set.macros && set.macros[i] || m);
  let nr = 1;

  // ---------- lettura ----------
  const read = h('div', { class: 'cwread mono' }), empty = h('div', { class: 'cwempty' }), info = h('span', { class: 'cwinfo mono' });
  const word = w => {
    if (w === own()) return h('b', { class: 'me' }, w);
    if (CALL.test(w)) return h('button', { class: 'cwcall', title: 'Mettilo nel nuovo QSO', onclick: () => qso.pick(w) }, w);
    if (RST.test(w)) return h('button', { class: 'cwrst', title: 'Mettilo come rapporto ricevuto', onclick: () => qso.put('rstR', w.replace(/N/g, '9')) }, w);
    return w;
  };
  const body = s => s.split('\n').flatMap((row, k) => [k ? h('br') : null, ...row.split(/(\s+)/).map(w => /^\s*$/.test(w) ? w : word(w))]).filter(x => x !== null && x !== '');
  const atEnd = () => read.scrollHeight - read.scrollTop - read.clientHeight < 30;
  function show(l) {
    let e = lines.get(l.id); const low = atEnd();
    if (!e) {
      const txt = h('span', { class: 'txt' }), hh = `${l.time.slice(0, 2)}:${l.time.slice(2, 4)}`;
      e = { txt, el: h('div', { class: 'cwline' + (l.tx ? ' tx' : ''), style: l.tx ? '' : '--c:#34d399' }, h('i', null, l.tx ? 'TX' : 'RX'), h('small', null, hh), h('div', null, txt)) };
      lines.set(l.id, e); read.append(e.el);
      while (lines.size > 500) { const [k, o] = lines.entries().next().value; o.el.remove(); lines.delete(k); }
    }
    e.l = l; e.txt.replaceChildren(...body(l.text)); empty.classList.toggle('hidden', lines.size > 0); if (low) read.scrollTop = read.scrollHeight;
  }
  const text = () => [...lines.values()].map(({ l }) => `${l.time.slice(0, 2)}:${l.time.slice(2, 4)}Z ${l.mhz ? l.mhz.toFixed(3) + ' ' : ''}[${l.tx ? 'TX' : 'RX'}] ${l.text.trim()}`).join('\r\n');
  const some = f => () => lines.size ? f() : toast('Non c\'è ancora nessun testo', 'warn');
  const copy = h('button', { class: 'small', onclick: some(async () => { try { await navigator.clipboard.writeText(text()); toast('Testo copiato', 'ok'); } catch (e) { toast(e.message, 'error'); } }) }, 'Copia');
  const wipe = h('button', { class: 'small', onclick: async () => { try { load(await call('rtty.clear')); } catch (e) { toast(e.message, 'error'); } } }, 'Cancella');
  const save = h('button', { class: 'small', onclick: some(() => { const d = new Date().toISOString(); download(`RTTY_${d.slice(0, 10)}_${d.slice(11, 16).replace(':', '')}.txt`, text() + '\r\n'); }) }, 'Salva…');
  const tune = (hz, exact) => call('rtty.tune', { hz, exact: exact ? 'true' : '' }).then(update).catch(e => toast(e.message, 'error'));
  const chk = (k, label, title) => { const b = h('input', { type: 'checkbox', onchange: () => change({ [k]: b.checked }) }); return [b, h('label', { class: 'chk', title }, b, label)]; };
  const [rev, revL] = chk('reverse', 'Inverti', 'Scambia mark e space: serve se il testo esce incomprensibile su un segnale forte');
  const [afc, afcL] = chk('afc', 'AFC', 'Segue da sola piccoli spostamenti del segnale');
  const sq = h('input', { type: 'range', min: '0', max: '20', step: '1', title: 'Squelch: sotto questo rapporto segnale/rumore il testo non viene mostrato', onchange: () => change({ squelch: +sq.value }) });
  // velocità e shift: 45,45 baud e 170 Hz per i radioamatori; 50 baud e 450 Hz per le stazioni meteo DWD
  const SPEEDS = [['45.45/170', '45,45 Bd · 170 Hz (radioamatori)'], ['50/170', '50 Bd · 170 Hz'], ['50/450', '50 Bd · 450 Hz (DWD meteo)'], ['50/425', '50 Bd · 425 Hz'], ['50/85', '50 Bd · 85 Hz'], ['75/170', '75 Bd · 170 Hz'], ['75/850', '75 Bd · 850 Hz'], ['100/850', '100 Bd · 850 Hz']];
  const speed = select(SPEEDS, '45.45/170', { title: 'Velocità e shift del segnale da leggere', onchange: () => { const [b, s] = speed.value.split('/').map(Number); change({ baud: b, shift: s, usos: b === 45.45 && s === 170 }); } /* le stazioni di servizio (DWD) non usano l'USOS */ });
  const toneIn = h('input', { type: 'number', class: 'mono', min: '300', max: '3200', step: '5', title: 'Frequenza audio del centro tra mark e space', onchange: () => tune(+toneIn.value, true) });

  // ---------- trasmissione ----------
  const inp = h('textarea', { class: 'mono cwin rtin', rows: '2', placeholder: 'Scrivi il testo da trasmettere, Invio = trasmetti, Maiusc+Invio = a capo', spellcheck: 'false', maxlength: '1000',
    onkeydown: e => { if (e.key === 'Enter' && !e.shiftKey) { e.preventDefault(); if (inp.value.trim()) send(inp.value, true); } } });
  const go = h('button', { class: 'cwgo', onclick: () => light.tx ? halt() : inp.value.trim() ? send(inp.value, true) : inp.focus() });
  const wantMode = () => set.rig === 'data' ? 'PKTUSB' : 'RTTY';
  const dataBtn = h('button', { class: 'small hidden', onclick: () => toMode(wantMode()) });
  const foot = h('span', { class: 'muted' });
  const change = async a => { try { load(await call('rtty.set', a), true); } catch (e) { toast(e.message, 'error', 6000); } };
  const halt = () => call('rtty.stop').then(update).catch(e => toast(e.message, 'error', 8000));
  async function send(s, typed) {
    if (!light.ready) { toast(light.fsk ? 'Scegli prima la porta COM della manipolazione FSK (☰)' : 'Configura prima la trasmissione nella scheda FT8-FT4-FT2: uscita audio e PTT', 'warn', 6000); return; }
    const q = qso.get(), v = { MYCALL: own(), CALL: q.call, RST: q.rst || '599', NAME: q.name, MYNAME: S.settings.myName, MYQTH: S.settings.myCity, MYGRID: (S.settings.grid || '').slice(0, 6), NR: String(nr).padStart(3, '0') };
    const names = { MYCALL: 'il tuo nominativo', CALL: 'il nominativo del corrispondente', NAME: 'il nome del corrispondente', MYNAME: 'il tuo nome', MYQTH: 'la tua città', MYGRID: 'il tuo locatore' };
    let miss = ''; s = s.replace(/\{(\w+)\}/g, (m, k) => { k = k.toUpperCase(); if (!v[k]) { miss ||= names[k] || m; return ''; } return v[k]; });
    if (miss) { toast(`Per questo testo manca ${miss}`, 'warn', 6000); return; }
    try { update(await call('rtty.send', { text: s.replace(/\n/g, '\r\n') })); if (typed) inp.value = ''; } catch (e) { toast(e.message, 'error', 6000); }
  }
  const mac = h('div', { class: 'cwmac' }); let macKey = '';
  const press = i => send(macros()[i][1]);
  function drawMacros() {
    const k = JSON.stringify(macros()); if (k === macKey) return; macKey = k;
    mac.replaceChildren(...macros().map(([n, s], i) => h('button', { title: s, onclick: () => press(i) }, h('small', null, 'F' + (i + 1)), h('span', null, n))));
  }
  const keys = e => {
    if (e.key === 'Escape' && light.tx) { e.preventDefault(); e.stopPropagation(); halt(); return; }
    if (!document.getElementById('modal').classList.contains('hidden')) return;
    const m = /^F(\d+)$/.exec(e.key); if (!m || +m[1] > 12 || e.ctrlKey || e.altKey || e.shiftKey || e.metaKey) return;
    e.preventDefault(); if (!e.repeat) press(m[1] - 1);
  };
  document.addEventListener('keydown', keys, true);

  function setup() {
    const rows = macros().map(([n, s], i) => [h('input', { value: n, maxlength: '14' }), h('textarea', { class: 'mono', rows: '2', maxlength: '600' }, s), i]);
    const usos = h('input', { type: 'checkbox' }); usos.checked = set.usos !== false;
    const rigSel = select([['rtty', 'RTTY-L (FSK: la radio genera i toni)'], ['data', 'DATA-U (AFSK dalla scheda audio)']], set.rig === 'data' ? 'data' : 'rtty');
    const portSel = h('select', null, h('option', { value: '' }, 'Come il tasto CW' + (S.settings.cw?.port ? ` (${S.settings.cw.port})` : '')));
    call('rig.ports').then(p => { for (const x of new Set([...(p || []), set.fskPort].filter(Boolean))) portSel.append(h('option', { value: x }, x)); portSel.value = set.fskPort || ''; }).catch(() => {});
    const lineSel = select([['rts', 'RTS'], ['dtr', 'DTR']], set.fskLine === 'dtr' ? 'dtr' : 'rts');
    const finv = h('input', { type: 'checkbox' }); finv.checked = !!set.fskInvert;
    const markIn = h('input', { type: 'number', class: 'mono', min: '1000', max: '2500', step: '5', value: String(set.markHz || 2125), style: 'width:80px' });
    const ok = async () => {
      try { load(await call('rtty.set', { usos: usos.checked, rig: rigSel.value, fskPort: portSel.value, fskLine: lineSel.value, fskInvert: finv.checked, markHz: Math.min(2500, Math.max(1000, +markIn.value || 2125)), macros: rows.map(([n, s, i]) => [n.value.trim() || MACROS[i][0], s.value.trim() || MACROS[i][1]]) }), true); macKey = ''; drawMacros(); closeModal(); toast('Impostazioni RTTY salvate', 'ok'); }
      catch (e) { toast(e.message, 'error', 6000); }
    };
    openModal(h('div', { class: 'dialog' }, h('header', null, 'Impostazioni RTTY'), h('div', { class: 'body' }, h('div', { style: 'grid-column:1/-1;flex:1;min-width:0' },
      h('label', { class: 'chk' }, usos, 'Dopo uno spazio torna alle lettere (USOS), come quasi tutti i programmi'),
      h('div', { class: 'rtset' },
        h('label', null, 'Modo dei tasti di banda', rigSel),
        h('label', null, 'Porta COM FSK', portSel), h('label', null, 'Linea', lineSel), h('label', null, 'Mark Hz', markIn),
        h('label', { class: 'chk' }, finv, 'Inverti FSK')),
      h('div', { class: 'hint', style: 'margin:10px 0' }, 'Velocità e shift si scelgono nel riquadro di lettura (45,45 baud e 170 Hz per i radioamatori). In RTTY-L e RTTY-U la radio genera mark e space: il programma muove la linea scelta della porta COM «Standard» (la stessa del tasto CW va bene) e va in trasmissione dal CAT. Nel menu RTTY della radio imposta RTTY SHIFT PORT sulla stessa linea (RTS o DTR) e lascia shift 170 Hz; «Mark Hz» è la frequenza di mark del menu (di solito 2125). Se il corrispondente ti legge invertito, usa «Inverti FSK» o la polarità TX della radio. In DATA-U i toni li genera la scheda audio, con uscita, PTT e livello della scheda FT8-FT4-FT2.'),
      h('h3', { style: 'margin:14px 0 6px' }, 'Testi F1-F12'),
      h('div', { class: 'cwedit' }, ...rows.flatMap(([n, s, i]) => [h('b', { class: 'mono' }, 'F' + (i + 1)), n, s])),
      h('div', { class: 'hint', style: 'margin-top:8px' }, 'Nei testi {MYCALL} {CALL} {RST} {NAME} {MYNAME} {MYQTH} {MYGRID} prendono i valori dal nuovo QSO e dalle impostazioni, {NR} è il numero progressivo (sale a ogni QSO salvato). Un a capo nel testo diventa un a capo in RTTY.'))),
    h('footer', null, h('button', { onclick: closeModal }, t('Annulla')), h('button', { class: 'primary', onclick: ok }, t('Salva')))));
  }

  // ---------- stato ----------
  function load(r, only) {
    set = S.settings.rtty = r.settings; if (!only) { lines.clear(); read.replaceChildren(); }
    update(r.light); if (!only) for (const l of r.lines) show(l);
    { const v = `${+set.baud || 45.45}/${+set.shift || 170}`; if (![...speed.options].some(o => o.value === v)) speed.append(h('option', { value: v }, v.replace('/', ' Bd · ') + ' Hz')); speed.value = v; }
    rev.checked = !!set.reverse; afc.checked = set.afc !== false; sq.value = set.squelch ?? 3; drawMacros(); draw();
  }
  function update(l) { light = l; draw(); }
  function draw() {
    const l = light; scope.set({ pair: l.on ? [l.mark, l.space] : null, tone: 0 });
    info.textContent = l.tx ? 'TX 45 baud' : l.on ? [`${Math.round(l.center)} Hz`, `SNR ${l.snr} dB`, l.open ? 'aperto' : 'squelch'].join(' · ') : '';
    info.classList.toggle('dim', !l.tx && l.on && !l.open);
    if (document.activeElement !== toneIn) toneIn.value = Math.round(l.center);
    const m = mode(); dataBtn.textContent = set.rig === 'data' ? 'Metti la radio in DATA-U' : 'Metti la radio in RTTY-L'; dataBtn.classList.toggle('hidden', !m || ['PKTUSB', 'USB', 'PKTLSB', 'LSB', 'RTTY', 'RTTYR'].includes(m));
    empty.textContent = l.on ? 'In ascolto: clicca sul waterfall su uno dei due toni di un segnale RTTY.' : 'Avvia la ricezione per leggere l\'RTTY.';
    go.textContent = l.tx ? 'Ferma' : 'Trasmetti'; go.classList.toggle('on', !!l.tx); panel.classList.toggle('air', !!l.tx); drawMacros();
    foot.textContent = (l.rest ? `In coda: ${l.rest.trim().slice(0, 60)} · ` : '') + (l.fsk ? (l.ready ? `FSK su ${l.fskPort} ${(set.fskLine || 'rts').toUpperCase()}, PTT dal CAT · Esc ferma la trasmissione` : 'FSK: scegli la porta COM con ☰') : l.ready ? 'AFSK: uscita audio e PTT della scheda FT8-FT4-FT2 · Esc ferma la trasmissione' : 'Trasmissione da configurare nella scheda FT8-FT4-FT2');
  }
  const panel = h('section', { class: 'rpanel cwp rttyp' }, h('header', null, h('b', null, 'Lettura RTTY'), info, copy, wipe, save),
    h('div', { class: 'rtctl' }, h('label', { class: 'lab' }, 'Centro Hz', toneIn), speed, revL, afcL, h('label', { class: 'lab', title: sq.title }, 'Squelch', sq), dataBtn),
    h('div', { class: 'cwbox' }, read, empty),
    h('div', { class: 'cwtx' }, h('span', { class: 'lab' }, 'TX'), inp, go, h('button', { title: 'USOS e testi F1-F12', onclick: setup }, '☰')), mac,
    h('div', { class: 'cwfoot' }, foot));
  const off = on('rtty', e => { if (e.line) show(e.line); update(e.light); });
  const offSaved = on('qso.added', () => { nr++; });
  const ro = new ResizeObserver(() => fit());
  // la lettura prende lo spazio che resta, così tasti e testi pronti si vedono senza scorrere
  function fit() {
    const g = panel.closest('.rgrid'); if (!g || panel.closest('.qcell')) return; const top = panel.getBoundingClientRect().top - g.getBoundingClientRect().top + g.scrollTop, k = Math.max(96, Math.min(460, Math.floor(g.clientHeight - top - (panel.offsetHeight - read.offsetHeight) - 10)));
    if (Math.abs(k - read.offsetHeight) > 1) { const low = atEnd(); read.style.height = k + 'px'; if (low) read.scrollTop = read.scrollHeight; }
  }
  setTimeout(() => { const g = panel.closest('.rgrid'); if (g && !panel.closest('.qcell')) { ro.observe(g); ro.observe(mac); } fit(); });
  scope.el.addEventListener('click', e => { const hz = Math.round(scope.hz(e.clientX)); if (hz >= 300 && hz <= 3200) tune(hz); }); scope.el.style.cursor = 'crosshair'; scope.el.title = 'Clic su un segnale RTTY: si sintonizza su mark e space';
  drawMacros(); draw(); call('rtty.on').then(r => load(r)).catch(e => toast(e.message, 'error'));
  return { el: panel, draw, close() { off(); offSaved(); ro.disconnect(); document.removeEventListener('keydown', keys, true); call('rtty.off').catch(() => {}); if (light.tx) halt(); } };
}
