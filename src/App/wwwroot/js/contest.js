// Pagina operativa dei contest: riga di inserimento veloce, tasti F, punteggio, moltiplicatori e mappa della banda.
import { S, store, call, on, h, t, toast, select, field, download, openModal, closeModal, confirmDialog, nav, bandOf, bandColor, num } from './core.js';
import { CMACROS, contestMacros, contestVars } from './contestbar.js';

const DIAL = { // frequenze di partenza (MHz), finché non se ne usa un'altra
  CW: { '160m': 1.830, '80m': 3.530, '40m': 7.020, '20m': 14.030, '15m': 21.030, '10m': 28.030, '6m': 50.090, '4m': 70.185, '2m': 144.050, '70cm': 432.050, '23cm': 1296.050 },
  SSB: { '160m': 1.850, '80m': 3.700, '40m': 7.150, '20m': 14.200, '15m': 21.250, '10m': 28.500, '6m': 50.150, '4m': 70.200, '2m': 144.300, '70cm': 432.200, '23cm': 1296.200 },
  RTTY: { '80m': 3.590, '40m': 7.045, '20m': 14.090, '15m': 21.090, '10m': 28.090 },
};
const KIND = { CW: 'CW', PH: 'SSB', RY: 'RTTY', DG: 'FT8' }, RIG = { USB: 'SSB', LSB: 'SSB', AM: 'SSB', FM: 'FM', FMN: 'FM', CW: 'CW', CWR: 'CW', RTTY: 'RTTY', RTTYR: 'RTTY', PKTUSB: 'RTTY', PKTLSB: 'RTTY' };
const p2 = n => String(n).padStart(2, '0'), stamp = d => `${d.getUTCFullYear()}${p2(d.getUTCMonth() + 1)}${p2(d.getUTCDate())}${p2(d.getUTCHours())}${p2(d.getUTCMinutes())}`;
const when = s => /^\d{12}$/.test(s || '') ? new Date(Date.UTC(+s.slice(0, 4), +s.slice(4, 6) - 1, +s.slice(6, 8), +s.slice(8, 10), +s.slice(10, 12))) : null;
const show = s => { const d = when(s); return d ? `${p2(d.getUTCDate())}/${p2(d.getUTCMonth() + 1)}/${d.getUTCFullYear()} ${p2(d.getUTCHours())}:${p2(d.getUTCMinutes())}` : ''; };
const typed = s => { const m = /^\s*(\d{1,2})\/(\d{1,2})\/(\d{4})\s+(\d{1,2}):(\d{2})\s*$/.exec(s); return m ? m[3] + p2(+m[2]) + p2(+m[1]) + p2(+m[4]) + m[5] : null; };
const lastDial = {}; // ultima frequenza per banda e modo, finché il programma è aperto

export default function (view) {
  let st = null, defs = [], dead = false; const offs = [], ends = [];
  const box = h('div', { class: 'ctpage' }); view.append(box);
  async function load() {
    try { [st, defs] = await Promise.all([call('contest.state'), call('contest.defs')]); } catch (e) { toast(e.message, 'error'); return; }
    if (dead) return; S.settings.contest = st.settings; if (st.on) operate(); else choose();
  }

  // ---------- scelta del contest ----------
  function choose() {
    const now = stamp(new Date()), live = d => d.start && d.start <= now && d.end > now;
    const l = [...defs].sort((a, b) => (live(b) - live(a)) || (a.start || '9').localeCompare(b.start || '9'));
    box.replaceChildren(h('div', { class: 'row', style: 'margin-bottom:12px' }, h('h2', { style: 'margin:0' }, 'Scegli il contest'), h('span', { class: 'right row' },
      st.settings.name ? h('button', { class: 'primary', onclick: async () => { try { st = await call('contest.set', { on: true }); operate(); } catch (e) { toast(e.message, 'error'); } } }, `Riprendi ${st.settings.name}`) : null,
      h('button', { onclick: () => setup({ id: '', name: '', cabrillo: '' }) }, 'Un contest fuori elenco'), h('button', { class: 'ghost', onclick: () => nav('contestcal') }, 'Calendario contest'))),
    h('div', { class: 'ctcards' }, l.map(d => h('button', { class: 'ctcard' + (live(d) ? ' live' : ''), onclick: () => setup(d) }, h('b', null, d.name), h('span', { class: 'muted' }, d.kinds.map(k => KIND[k]).join(' ') + ' · ' + d.bands.join(' ')),
      h('span', null, live(d) ? h('span', { class: 'badge err' }, 'In corso') : d.start ? `${show(d.start)} UTC` : 'Ogni mese, vedi il calendario')))));
  }

  /** Dati della sessione: contest, periodo e scambio. */
  function setup(d, edit) {
    const s = edit ? st.settings : {}, now = new Date(), today = stamp(now).slice(0, 8) + '0000', soon = d.start && when(d.start) - now < 3 * 864e5;
    const nm = h('input', { class: 'mono', value: edit ? s.name : d.cabrillo, maxlength: '32', placeholder: 'es. CQ-WW-SSB' });
    const since = h('input', { class: 'mono', value: show(edit ? s.since : soon ? d.start : today), placeholder: '24/10/2026 00:00' }), until = h('input', { class: 'mono', value: show(edit ? s.until : soon ? d.end : ''), placeholder: 'facoltativa' });
    const exch = h('input', { class: 'mono', value: edit ? s.exch || '' : '', maxlength: '20', placeholder: { cq: 'vuoto = la tua zona CQ', itu: 'vuoto = la tua zona ITU', prov: 'vuoto = la tua provincia', asc: 'codice della tua sezione, es. R01', pwr: 'vuoto = la tua potenza', age: 'la tua età', grid: 'vuoto = il tuo locatore', 'nr grid': 'vuoto = il tuo locatore', 'nr iota': 'solo dalle isole, es. EU025' }[d.sent] || 'vuoto = solo il numero' });
    const start = h('input', { type: 'number', class: 'mono', min: '1', value: edit ? s.start || 1 : 1 }), goal = h('input', { type: 'number', class: 'mono', min: '0', value: edit ? s.goal || 0 : 0 });
    const box1 = (on, text) => { const i = h('input', { type: 'checkbox' }); i.checked = on; return [i, h('label', { class: 'chk c6' }, i, text)]; };
    const [cut, cutL] = box1(edit && s.cut, 'In CW manda le cifre tagliate (0 = T, 9 = N)'), [esm, esmL] = box1(!edit || s.esm !== false, 'In CW Invio trasmette da solo il testo giusto'), [dm, dmL] = box1(!edit || s.dupeMode !== false, 'La stessa stazione vale in ogni modo');
    const pts = h('input', { type: 'number', class: 'mono', min: '0', value: edit ? s.pts ?? 1 : 1 }), mult = select([['', 'Nessuno'], ['dxcc', 'Paesi'], ['cq', 'Zone CQ'], ['wpx', 'Prefissi'], ['exch', 'Scambio ricevuto']], edit ? s.mult || '' : ''), scope = select([['band', 'Per banda'], ['bandmode', 'Per banda e modo'], ['mode', 'Per modo'], ['once', 'Una volta sola']], edit ? s.scope || 'band' : 'band');
    const ok = async () => {
      const n = nm.value.trim().toUpperCase(); if (!/^[A-Z0-9-]{2,32}$/.test(n)) { toast('Nel nome usa solo lettere, cifre e trattini', 'warn'); nm.focus(); return; }
      const a = typed(since.value), b = until.value.trim() ? typed(until.value) : ''; if (a === null || b === null) { toast('Scrivi data e ora così: 24/10/2026 00:00', 'warn'); return; }
      if (['asc', 'age'].includes(d.sent) && !exch.value.trim()) { toast('Scrivi lo scambio che trasmetti', 'warn'); exch.focus(); return; }
      try {
        st = await call('contest.set', { on: true, id: d.id, name: n, since: a, until: b, exch: exch.value.trim().toUpperCase(), start: Math.max(1, Math.round(+start.value) || 1), goal: Math.max(0, Math.round(+goal.value) || 0), cut: cut.checked, esm: esm.checked, ...(d.id ? {} : { pts: Math.max(0, Math.round(+pts.value) || 0), mult: mult.value, scope: scope.value, dupeMode: dm.checked }) });
        S.settings.contest = st.settings; closeModal(); operate();
      } catch (e) { toast(e.message, 'error'); }
    };
    openModal(h('div', { class: 'dialog' }, h('header', null, d.id ? d.name : 'Contest fuori elenco'), h('div', { class: 'body' }, h('div', { style: 'grid-column:1/-1;flex:1;min-width:0' },
      h('div', { class: 'form' }, field('Nome per Cabrillo e log', nm, 'c4'), field('Inizio (UTC)', since, 'c4'), field('Fine (UTC)', until, 'c4'),
        field('Scambio fisso che trasmetti', exch, 'c6'), field('Primo numero', start, 'c3'), field('Obiettivo di QSO', goal, 'c3'),
        d.id ? null : [field('Punti per QSO', pts, 'c3'), field('Moltiplicatori', mult, 'c5'), field('Valgono', scope, 'c4'), dmL], esmL, cutL),
      d.note ? h('div', { class: 'note', style: 'margin-top:12px' }, d.note) : null,
      h('div', { class: 'hint', style: 'margin-top:12px' }, 'Contano i QSO del log con questo nome di contest, dall\'inizio in poi. Puoi chiudere e riprendere quando vuoi.'))),
    h('footer', null, h('button', { onclick: closeModal }, t('Annulla')), h('button', { class: 'primary', onclick: ok }, edit ? t('Salva') : 'Comincia'))));
  }

  // ---------- pagina operativa ----------
  function operate() {
    while (ends.length) ends.pop()();
    let rig = S.rig || {}, light = {}, chk = null, seq = 0, tm = 0, startAt = 0, sentTo = '', forceKey = '', own = false, tab = 'map', marks = new Map(), marksKey = '', loading = false, again = false;
    const rule = () => st.rule, def = () => defs.find(d => d.id === st.settings.id) || { id: '', sent: 'nr', kinds: [], bands: [] };
    const modes = () => rule().kinds.length ? rule().kinds.map(k => KIND[k]) : ['SSB', 'CW', 'RTTY'];
    // nominativo, rapporti e scambio
    const callI = h('input', { class: 'ctcall mono', placeholder: 'NOMINATIVO', maxlength: '14', spellcheck: 'false', autocomplete: 'off' }), rstS = h('input', { class: 'mono ctrst', tabindex: '-1', maxlength: '3', title: 'Rapporto dato' }), rstR = h('input', { class: 'mono ctrst', tabindex: '-1', maxlength: '3', title: 'Rapporto ricevuto' });
    const ex = h('input', { class: 'ctex mono', placeholder: 'SCAMBIO', maxlength: '24', spellcheck: 'false', autocomplete: 'off' });
    const freqI = h('input', { class: 'mono', style: 'width:92px', title: 'Frequenza in kHz' }), modeS = select(modes(), modes()[0], { title: 'Modo' });
    const run = h('button', { title: 'Run: chiami CQ e gli altri rispondono', onclick: () => setRun(true) }, 'RUN'), sp = h('button', { title: 'S&P: cerchi e chiami tu', onclick: () => setRun(false) }, 'S&P');
    const verdict = h('div', { class: 'ctverdict' }), partial = h('div', { class: 'ctpartial' }), macros = h('div', { class: 'cwmac ctmac' }), sentL = h('b', { class: 'mono ctsent' }), cwNote = h('span', { class: 'hint' });
    const bandBar = h('div', { class: 'ctbands' }), tiles = h('div', { class: 'cttiles' }), sum = h('div', { class: 'card' }), side = h('div', { class: 'card ctside' }), log = h('div', { class: 'card ctlog' }), clock = h('span', { class: 'mono' });
    const logBtn = h('button', { class: 'primary', onclick: () => save(false) }, 'Registra');

    const freq = () => rig.connected ? rig.freq : (parseFloat(freqI.value.replace(',', '.')) || 0) / 1000, band = () => bandOf(freq());
    // in DATA la radio può essere in RTTY o in FT8: vale quello che il contest ammette
    const mode = () => { if (!rig.connected) return modeS.value; const m = RIG[rig.mode] || 'SSB'; return m === 'RTTY' && !modes().includes('RTTY') && modes().includes('FT8') ? 'FT8' : m; };
    const cwReady = () => mode() === 'CW' && light.ready, defRst = () => ['CW', 'RTTY'].includes(mode()) ? '599' : '59';
    let rstMode = ''; const fixRst = () => { const r = defRst(); if (r !== rstMode) { rstMode = r; rstS.value = rstR.value = r; } };

    function setRun(on) { st.settings.run = on; run.classList.toggle('active', on); sp.classList.toggle('active', !on); sentTo = ''; call('contest.set', { run: on }).catch(() => {}); callI.focus(); }
    function clear() { callI.value = ''; ex.value = ''; own = false; rstMode = ''; fixRst(); chk = null; sentTo = ''; forceKey = ''; startAt = 0; seq++; drawCheck(); callI.focus(); }

    // ---------- testi CW ----------
    async function send(i) {
      if (mode() !== 'CW') return false; if (!light.ready) { toast('Configura prima il tasto CW nella pagina SSB-CW (☰)', 'warn'); return false; }
      const v = { MYCALL: (S.settings.callsign || '').toUpperCase(), CALL: callI.value.trim().toUpperCase(), RST: '5NN', NAME: '', MYNAME: S.settings.myName, MYQTH: S.settings.myCity, MYGRID: S.settings.grid, ...contestVars(st, true) }; let miss = '';
      const text = contestMacros()[i][1].replace(/\{(\w+)\}/g, (m, k) => { if (!v[k.toUpperCase()]) miss ||= k.toUpperCase(); return v[k.toUpperCase()] || ''; });
      if (miss) { toast(miss === 'CALL' ? 'Scrivi prima il nominativo' : `Per questo testo manca {${miss}}`, 'warn'); return false; }
      try { light = (await call('cw.send', { text })) || light; return true; } catch (e) { toast(e.message, 'error', 6000); return false; }
    }
    function drawMacros() {
      const cw = mode() === 'CW'; macros.classList.toggle('hidden', !cw); if (cw) macros.replaceChildren(...contestMacros().map(([n, s], i) => h('button', { title: s, tabindex: '-1', onclick: () => { send(i); callI.focus(); } }, h('small', null, 'F' + (i + 1)), h('span', null, n))));
      cwNote.textContent = !cw ? 'Invio: passa allo scambio, poi registra.' : !light.ready ? 'Tasto CW da configurare nella pagina SSB-CW: per ora Invio registra soltanto.' : st.settings.esm === false ? 'Invio registra; i testi partono con F1-F12.' : st.settings.run ? 'Invio: CQ → scambio → TU e registra. Esc ferma la trasmissione.' : 'Invio: il tuo nominativo → scambio e registra. Esc ferma la trasmissione.';
    }
    function editMacros() {
      const rows = contestMacros().map(([n, s]) => [h('input', { value: n, maxlength: '14' }), h('input', { class: 'mono', value: s, maxlength: '300' })]);
      const ok = async () => { try { const c = await call('contest.set', { macros: rows.map(([n, s], i) => [n.value.trim() || CMACROS[i][0], s.value.trim() || CMACROS[i][1]]) }); S.settings.contest = c.settings; closeModal(); drawMacros(); } catch (e) { toast(e.message, 'error'); } };
      openModal(h('div', { class: 'dialog' }, h('header', null, 'Testi F1-F12 del contest'), h('div', { class: 'body' }, h('div', { style: 'grid-column:1/-1;flex:1;min-width:0' }, h('div', { class: 'cwedit' }, rows.flatMap(([n, s], i) => [h('b', { class: 'mono' }, 'F' + (i + 1)), n, s])),
        h('div', { class: 'hint', style: 'margin-top:8px' }, '{MYCALL} {CALL} {NR} (numero) {EXCH} (parte fissa) {SENT} (scambio completo). Con Invio partono F1 (CQ), F2 (scambio), F3 (TU), F4 (il tuo nominativo) e F11 (scambio in S&P).'))),
      h('footer', null, h('button', { onclick: closeModal }, t('Annulla')), h('button', { class: 'primary', onclick: ok }, t('Salva')))));
    }

    // ---------- controllo mentre si scrive ----------
    async function check() {
      const c = callI.value.trim().toUpperCase(), my = ++seq; if (c.length < 2) { chk = null; drawCheck(); return; }
      try { const r = await call('contest.check', { call: c, band: band(), mode: mode(), exch: own ? ex.value : '' }); if (my !== seq || dead) return; chk = r; if (r.ok && !own) ex.value = r.guess; drawCheck(); } catch { }
    }
    const later = () => { clearTimeout(tm); tm = setTimeout(check, 120); };
    function drawCheck() {
      const c = chk && chk.ok ? chk : null, out = [];
      if (c) {
        const off = /non vale in questo contest/.test(c.problem);
        if (c.dupe) out.push(h('span', { class: 'ctbig bad' }, 'DOPPIO')); else if (off) out.push(h('span', { class: 'ctbig bad' }, c.problem)); else if (c.mults.length) out.push(h('span', { class: 'ctbig mult' }, c.mults.length > 1 ? `${c.mults.length} moltiplicatori nuovi` : 'Moltiplicatore nuovo'), ...c.mults.map(m => h('span', { class: 'badge new' }, `${m.type}: ${m.key}`)));
        if (!c.dupe && !off) out.push(h('span', { class: 'badge ' + (c.points ? 'ok' : '') }, c.points === 1 ? '1 punto' : `${num(c.points)} punti`));
        if (c.country) out.push(h('span', null, c.country), c.az != null ? h('span', { class: 'muted' }, `${c.az}°`) : '');
        if (own && c.problem && !off) out.push(h('span', { class: 'badge warn' }, c.problem)); else if (!c.dupe && !off && !ex.value) out.push(h('span', { class: 'muted' }, 'Ricevi ' + c.expect));
        for (const b of c.before.slice(-6)) out.push(h('span', { class: 'badge', title: 'Già collegata' }, `${b.band} ${b.mode} ${b.time} · ${b.exch}`));
      }
      verdict.replaceChildren(...out); verdict.classList.toggle('dupe', !!(c && c.dupe)); verdict.classList.toggle('isnew', !!(c && !c.dupe && c.mults.length));
      const pl = (chk && chk.partial || []).filter(x => x !== callI.value.trim().toUpperCase());
      partial.replaceChildren(...pl.slice(0, 24).map(x => h('button', { class: 'small ghost mono', tabindex: '-1', onclick: () => { callI.value = x; own = false; check(); callI.focus(); } }, x)));
    }

    // ---------- registrazione ----------
    async function save(force) {
      const c = callI.value.trim().toUpperCase(); if (c.length < 3) { callI.focus(); return false; } const key = c + '|' + ex.value.trim() + '|' + band();
      try {
        const r = await call('contest.log', { call: c, freq: freq() ? freq().toFixed(5) : '', band: band(), mode: mode(), rstS: rstS.value, rstR: rstR.value, exch: ex.value, force: force || forceKey === key ? 'true' : '', recFrom: startAt ? String(Math.floor(startAt)) : '' });
        if (!r.saved) { forceKey = key; verdict.replaceChildren(h('span', { class: 'ctbig bad' }, r.problem), h('span', null, 'Invio di nuovo per registrarlo comunque')); return false; }
        clear(); return true;
      } catch (e) { toast(e.message, 'error', 6000); return false; }
    }
    /** Con Invio: in CW manda il testo giusto e registra; in fonia passa allo scambio e poi registra. */
    async function enter(e) {
      const c = callI.value.trim().toUpperCase(), inCall = e.target === callI;
      if (e.ctrlKey) { save(true); return; }
      const f = /^\d{4,7}([.,]\d+)?$/.exec(c) ? parseFloat(c.replace(',', '.')) / 1000 : 0; if (f) { if (bandOf(f)) { await tune(f); clear(); } else toast('Frequenza fuori dalle bande', 'warn'); return; }
      const esm = cwReady() && st.settings.esm !== false, key = c + '|' + ex.value.trim() + '|' + band();
      if (!c) { if (esm && st.settings.run) send(0); callI.focus(); return; }
      await check(); const good = chk && chk.ok && ex.value.trim() && !chk.problem;
      if (!esm) { if (inCall && !(good && sentTo === c)) { sentTo = c; ex.focus(); ex.select(); return; } save(false); return; }
      if (sentTo !== c) { if (await send(st.settings.run ? 1 : 3)) sentTo = c; ex.focus(); ex.select(); return; }
      if (!(own ? good : ex.value.trim()) || (chk && chk.dupe)) { if (forceKey !== key) { save(false); return; } }
      if (await send(st.settings.run ? 2 : 10)) save(false);
    }
    for (const i of [callI, ex, rstS, rstR]) i.addEventListener('keydown', e => {
      if (e.key === 'Enter') { e.preventDefault(); if (!e.repeat) enter(e); }
      else if (e.key === ' ' && i === callI) { e.preventDefault(); if (callI.value.trim()) { ex.focus(); ex.select(); } }
    });
    callI.addEventListener('input', () => { const at = callI.selectionStart; callI.value = callI.value.toUpperCase(); callI.setSelectionRange(at, at); if (!callI.value) startAt = 0; else if (!startAt) startAt = Date.now() / 1000; forceKey = ''; if (!own) ex.value = ''; later(); });
    ex.addEventListener('input', () => { own = true; forceKey = ''; later(); });
    const keys = e => {
      if (!document.getElementById('modal').classList.contains('hidden')) return;
      if (e.key === 'Escape') { e.preventDefault(); e.stopPropagation(); if (light.tx) call('cw.stop').then(l => { light = l; }).catch(x => toast(x.message, 'error')); else clear(); return; }
      const m = /^F(\d+)$/.exec(e.key); if (!m || +m[1] > 12 || e.ctrlKey || e.altKey || e.shiftKey || e.metaKey || mode() !== 'CW') return; e.preventDefault(); if (!e.repeat) send(m[1] - 1);
    };
    document.addEventListener('keydown', keys, true); ends.push(() => { document.removeEventListener('keydown', keys, true); clearTimeout(tm); if (light.tx) call('cw.stop').catch(() => {}); });

    // ---------- radio ----------
    async function tune(mhz, m) {
      m = m || mode(); if (!rig.connected) { freqI.value = (mhz * 1000).toFixed(1); if ([...modeS.options].some(o => o.value === m)) modeS.value = m; drawRig(); return; }
      try { await call('rig.recall', { mhz, mode: m === 'CW' ? 'CW' : m === 'RTTY' ? 'RTTY' : m === 'FT8' ? 'PKTUSB' : mhz < 10 ? 'LSB' : 'USB' }); } catch (e) { toast(e.message, 'error', 6000); }
    }
    const goBand = (b, m = modes().includes(mode()) ? mode() : modes()[0]) => tune(lastDial[b + m] || (DIAL[m] || DIAL.SSB)[b] || DIAL.SSB[b], m);
    let rigKey = '';
    function drawRig() {
      const b = band(), m = mode(), k = [rig.connected, b, m, light.ready, st.settings.run, st.settings.esm].join('|'); if (freq() > 0 && b) lastDial[b + m] = freq();
      freqI.disabled = modeS.disabled = !!rig.connected; if (rig.connected) { freqI.value = (rig.freq * 1000).toFixed(1); if ([...modeS.options].some(o => o.value === m)) modeS.value = m; }
      if (k === rigKey) return; rigKey = k; fixRst(); drawMacros();
      const bl = rule().bands.length ? rule().bands : ['160m', '80m', '40m', '20m', '15m', '10m'];
      bandBar.replaceChildren(...bl.map(x => h('button', { class: x === b ? 'active' : '', tabindex: '-1', style: `--c:${bandColor(x)}`, onclick: () => { goBand(x); callI.focus(); } }, x)), h('span', { class: 'ctgap' }), ...modes().filter(x => x !== 'FT8').map(x => h('button', { class: x === m ? 'active' : '', tabindex: '-1', onclick: () => { goBand(b || bl[0], x); callI.focus(); } }, x)));
      if (callI.value) later(); marksKey = ''; drawSide();
    }
    freqI.addEventListener('change', drawRig); modeS.addEventListener('change', drawRig);

    // ---------- punteggio, riepilogo e log ----------
    async function refresh() {
      if (loading) { again = true; return; } loading = true;
      try { const r = await call('contest.state'); if (!dead) { const was = st.settings; st = r; S.settings.contest = r.settings; if (!r.on || r.settings.name !== was.name) { load(); return; } draw(); } } catch { }
      loading = false; if (again) { again = false; refresh(); }
    }
    const tile = (n, v, sub, cls = '') => h('div', { class: 'cttile ' + cls }, h('small', null, n), h('b', { class: 'mono' }, v), h('span', null, sub || '\u00a0'));
    function draw() {
      const g = st.settings.goal; sentL.textContent = contestVars(st, false).SENT || '—';
      tiles.replaceChildren(tile('Punteggio stimato', num(st.score), `${st.points === 1 ? '1 punto' : num(st.points) + ' punti'} × ${st.mults}`, 'main'), tile('QSO', num(st.qsos), g ? `${Math.round(st.qsos / g * 100)}% di ${num(g)}` : st.dupes === 1 ? '1 doppio' : `${st.dupes} doppi`), tile('Moltiplicatori', num(st.mults), st.types.join(' + ')), tile('QSO all\'ora', num(st.rate10 || st.rate60), st.rate10 ? `${st.rate60} nell'ultima ora` : 'ultimi 60 minuti'), hours());
      sum.replaceChildren(h('h2', null, 'Riepilogo'), st.bands.length ? h('table', { class: 'simple cttab' }, h('thead', null, h('tr', null, ['Banda', 'QSO', 'Doppi', 'Punti', ...st.types].map(x => h('th', null, x)))), h('tbody', null, st.bands.map(b => h('tr', null, h('td', null, b.band), h('td', null, b.qso), h('td', null, b.dupe || ''), h('td', null, num(b.pts)), st.types.map(x => h('td', null, b.mults[x] || 0)))),
        h('tr', { class: 'tot' }, h('td', null, 'Totale'), h('td', null, st.qsos), h('td', null, st.dupes || ''), h('td', null, num(st.points)), st.types.map(x => h('td', null, st.bands.reduce((a, b) => a + (b.mults[x] || 0), 0)))))) : h('p', { class: 'muted' }, 'Il primo QSO apre il punteggio.'));
      log.replaceChildren(h('div', { class: 'row', style: 'margin-bottom:6px' }, h('h2', { style: 'margin:0' }, 'QSO del contest'), st.bad ? h('span', { class: 'badge warn' }, st.bad === 1 ? '1 da controllare' : `${st.bad} da controllare`) : null),
        st.log.length ? h('table', { class: 'simple' }, h('thead', null, h('tr', null, ['UTC', 'Nominativo', 'kHz', 'Modo', 'Inviato', 'Ricevuto', 'Punti', 'Moltiplicatori', ''].map(x => h('th', null, x)))), h('tbody', null, st.log.map(q => h('tr', { class: q.dupe ? 'isdupe' : q.problem ? 'isbad' : '', title: q.dupe ? 'Doppio: non conta' : q.problem }, h('td', { class: 'mono utc' }, `${q.time.slice(0, 2)}:${q.time.slice(2)}`), h('td', { class: 'mono' }, h('b', null, q.call)), h('td', { class: 'mono freq' }, q.freq ? (parseFloat(q.freq) * 1000).toFixed(1) : q.band), h('td', null, q.mode), h('td', { class: 'mono' }, q.sent), h('td', { class: 'mono' }, q.rcvd), h('td', { class: 'mono' }, q.dupe ? '—' : q.pts), h('td', null, q.mults.map(m => h('span', { class: 'badge new' }, m.key))),
          h('td', null, h('button', { class: 'small ghost', title: 'Correggi', onclick: () => edit(q) }, '✎'), h('button', { class: 'small ghost', title: 'Elimina', onclick: async () => { if (await confirmDialog('Eliminare il QSO?', `${q.call} · ${q.band} ${q.mode} · ${q.time.slice(0, 2)}:${q.time.slice(2)} UTC viene tolto dal log.`, 'Elimina', true)) call('qso.delete', { ids: [q.id] }).catch(e => toast(e.message, 'error')); } }, '✕')))))) : h('div', { class: 'empty' }, 'Nessun QSO registrato in questo contest.'));
      marksKey = ''; drawSide(); drawMacros();
    }
    function hours() {
      const n = new Date(), l = []; for (let i = 11; i >= 0; i--) { const d = new Date(n - i * 36e5), k = stamp(d).slice(0, 10); l.push([k, st.hours[k] || 0]); } const top = Math.max(1, ...l.map(x => x[1]));
      return h('div', { class: 'cttile cthours' }, h('small', null, 'QSO per ora, ultime 12 ore'), h('div', { class: 'ctbars' }, l.map(([k, v]) => h('i', { style: `height:${v ? Math.max(8, v / top * 100) : 2}%`, title: `${k.slice(8)}:00 UTC: ${v} QSO` }))));
    }
    function edit(q) {
      const c = h('input', { class: 'mono', value: q.call }), r = h('input', { class: 'mono', value: q.rst }), x = h('input', { class: 'mono', value: q.exch });
      const ok = async () => { try { const a = await call('contest.edit', { id: q.id, call: c.value, rst: r.value, exch: x.value }); closeModal(); if (a.problem) toast(a.problem, 'warn'); } catch (e) { toast(e.message, 'error'); } };
      openModal(h('div', { class: 'dialog narrow' }, h('header', null, 'Correggi il QSO'), h('div', { class: 'body', onkeydown: e => { if (e.key === 'Enter') ok(); } }, h('div', { class: 'form', style: 'flex:1' }, field('Nominativo', c, 'c5'), field('Rapporto ricevuto', r, 'c3'), field('Scambio ricevuto', x, 'c4'))), h('footer', null, h('button', { onclick: closeModal }, t('Annulla')), h('button', { class: 'primary', onclick: ok }, t('Salva')))));
    }

    // ---------- mappa della banda e moltiplicatori ----------
    async function drawSide() {
      const tabs = h('div', { class: 'tabs', style: 'margin-bottom:8px' }, [['map', 'Mappa della banda'], ['mult', 'Moltiplicatori']].map(([k, n]) => h('button', { class: tab === k ? 'active' : '', tabindex: '-1', onclick: () => { tab = k; marksKey = ''; drawSide(); } }, n)));
      if (tab === 'mult') { side.replaceChildren(tabs, multView()); return; }
      const b = band(), m = mode(), now = Date.now() / 1000, l = store.spots.filter(s => s.band === b && (s.mode === m || (m === 'SSB' && s.mode === 'PH')) && now - s.ts < 1800).sort((x, y) => x.freq - y.freq);
      const k = b + m + l.map(s => s.key).join() + st.count; if (k !== marksKey) { marksKey = k; try { const r = await call('contest.marks', { spots: l.map(s => ({ key: s.key, call: s.call, band: s.band, mode: m })) }); if (dead || tab !== 'map' || marksKey !== k) return; marks = new Map(r.map(x => [x.key, x])); } catch { return; } }
      const f = freq() * 1000, rows = []; let put = false; const here = () => h('div', { class: 'cthere' }, `▶ ${f.toFixed(1)}`);
      for (const s of l) { if (!put && s.freq > f) { rows.push(here()); put = true; } const v = marks.get(s.key) || {}; rows.push(h('button', { class: 'ctspot ' + (v.dupe ? 'old' : v.mult ? 'mult' : ''), tabindex: '-1', title: `${s.country} · da ${s.spotter} · ${Math.round((now - s.ts) / 60)} min${s.comment ? ' · ' + s.comment : ''}`, onclick: () => goSpot(s) }, h('span', { class: 'mono' }, s.freq.toFixed(1)), h('b', { class: 'mono' }, s.call), h('small', null, v.dupe ? 'già fatto' : v.mult ? `molt. ×${v.mult}` : v.pts ? `${v.pts} p.` : ''))); }
      if (!put && f) rows.push(here()); const sc = side.querySelector('.ctmap'), y = sc ? sc.scrollTop : 0;
      side.replaceChildren(tabs, h('div', { class: 'ctmap' }, l.length ? rows : h('p', { class: 'muted' }, store.cluster.connected || store.web ? `Nessuno spot recente in ${b || 'questa banda'} ${m}.` : 'Collega il DX cluster per vedere qui le stazioni della banda.'))); side.querySelector('.ctmap').scrollTop = y;
    }
    function goSpot(s) { if (st.settings.run) setRun(false); tune(s.freq / 1000); callI.value = s.call; own = false; ex.value = ''; sentTo = ''; startAt = Date.now() / 1000; check(); callI.focus(); }
    function multView() {
      const out = [], b = band(), m = mode(); if (!st.types.length) return h('p', { class: 'muted' }, 'Ancora nessun moltiplicatore.');
      for (const ty of st.types) {
        const per = st.worked[ty], all = st.universe[ty];
        for (const k of Object.keys(per)) { const have = new Set(per[k]); out.push(h('h3', null, [ty, k].filter(Boolean).join(' · '), ' ', h('small', { class: 'muted' }, all ? `${have.size} di ${all.length}` : have.size)), h('div', { class: 'ctmults' }, (all && (!k || k.split(' ')[0] === b) ? all : per[k]).map(x => h('span', { class: have.has(x) ? 'have' : '' }, x)))); }
      }
      return h('div', { class: 'ctmap' }, out);
    }

    // ---------- file ----------
    function cabrillo() {
      const c = st.settings.cat || {}, kinds = def().kinds, F = {}, sel = (k, o, d) => F[k] = select(o, c[k] ?? d), txt = (k, ph) => F[k] = h('input', { class: 'mono', value: c[k] || '', placeholder: ph || '' });
      const ok = async () => { const cat = {}; for (const k in F) cat[k] = F[k].value.trim(); try { const r = await call('contest.cabrillo', { cat }); st.settings.cat = cat; download(r.name, r.text); closeModal(); toast(r.bad ? `File Cabrillo creato, ma ${r.bad} QSO sono da controllare` : `File Cabrillo creato: ${r.qsos} QSO`, r.bad ? 'warn' : 'ok', 7000); } catch (e) { toast(e.message, 'error'); } };
      openModal(h('div', { class: 'dialog' }, h('header', null, 'File Cabrillo'), h('div', { class: 'body' }, h('div', { style: 'grid-column:1/-1;flex:1;min-width:0' }, h('div', { class: 'form' },
        field('Operatore', sel('operator', ['SINGLE-OP', 'MULTI-OP', 'CHECKLOG'], 'SINGLE-OP'), 'c3'), field('Assistenza (cluster)', sel('assisted', ['NON-ASSISTED', 'ASSISTED'], 'NON-ASSISTED'), 'c3'), field('Potenza', sel('power', ['HIGH', 'LOW', 'QRP'], 'LOW'), 'c3'), field('Banda', sel('band', ['ALL', '160M', '80M', '40M', '20M', '15M', '10M', '6M', '2M', '432', '1.2G'], 'ALL'), 'c3'),
        field('Modo', sel('mode', ['CW', 'SSB', 'RTTY', 'MIXED'], kinds.length === 1 ? KIND[kinds[0]] : 'MIXED'), 'c3'), field('Trasmettitori', sel('transmitter', ['ONE', 'TWO', 'UNLIMITED'], 'ONE'), 'c3'), field('Stazione', sel('station', ['FIXED', 'PORTABLE', 'MOBILE'], 'FIXED'), 'c3'), field('Overlay', txt('overlay', 'es. ROOKIE'), 'c3'),
        field('LOCATION', txt('location', def().id.startsWith('ARI-S') || def().id.startsWith('ARI-4') ? 'codice sezione, es. R01' : 'DX'), 'c4'), field('Operatori', txt('operators'), 'c4'), field('Club', txt('club'), 'c4')),
      h('div', { class: 'hint', style: 'margin-top:12px' }, 'Il cluster aperto conta di solito come assistenza. Il punteggio è una stima: quello ufficiale lo calcola l\'organizzatore. Il file si scarica sul PC, non viene inviato.'))), h('footer', null, h('button', { onclick: closeModal }, t('Annulla')), h('button', { class: 'primary', onclick: ok }, 'Crea il file'))));
    }
    const adif = async () => { try { const r = await call('contest.adif'); download(r.name, r.text); } catch (e) { toast(e.message, 'error'); } };
    const stop = async () => { try { st = await call('contest.set', { on: false }); S.settings.contest = st.settings; while (ends.length) ends.pop()(); choose(); } catch (e) { toast(e.message, 'error'); } };
    function tick() {
      const a = when(st.settings.since), b = when(st.settings.until), n = Date.now(), left = x => { const m = Math.max(0, Math.round(x / 6e4)); return `${Math.floor(m / 60)} h ${p2(m % 60)} min`; };
      clock.textContent = a && a > n ? `comincia fra ${left(a - n)}` : b ? b > n ? `mancano ${left(b - n)}` : 'finito' : '';
    }

    box.replaceChildren(
      h('div', { class: 'cthead' }, h('div', null, h('b', null, rule().name), h('span', { class: 'muted' }, clock)), h('span', { class: 'right row' }, h('button', { class: 'small', onclick: () => setup(def(), true) }, 'Dati del contest'), h('button', { class: 'small', onclick: editMacros }, 'Testi F1-F12'), h('button', { class: 'small', onclick: adif }, 'ADIF'), h('button', { class: 'small', onclick: cabrillo }, 'Cabrillo'), h('button', { class: 'small ghost', onclick: stop }, 'Chiudi il contest'))),
      tiles, h('div', { class: 'ctgrid' }, h('div', { class: 'ctmain' },
        h('div', { class: 'card ctentry' }, h('div', { class: 'row' }, h('div', { class: 'ctrun' }, run, sp), bandBar, h('span', { class: 'right row' }, freqI, modeS)),
          h('div', { class: 'ctline' }, callI, rstS, h('span', { class: 'ctlab' }, h('small', null, 'Invii'), sentL), rstR, ex, logBtn), verdict, partial, macros, h('div', { class: 'row' }, cwNote, h('span', { class: 'hint right' }, 'Spazio: allo scambio · Ctrl+Invio: registra comunque · una frequenza in kHz nel nominativo sposta la radio'))),
        log), h('div', { class: 'ctright' }, sum, side)));
    run.classList.toggle('active', st.settings.run !== false); sp.classList.toggle('active', st.settings.run === false); st.settings.run = st.settings.run !== false;
    if (!rig.connected) { const b0 = rule().bands.includes('20m') || !rule().bands.length ? '20m' : rule().bands[0], m0 = modes().find(x => x !== 'FT8') || 'SSB'; modeS.value = m0; freqI.value = ((DIAL[m0] || DIAL.SSB)[b0] * 1000).toFixed(1); }
    const T1 = setInterval(() => { tick(); }, 10000), T2 = setInterval(refresh, 60000), T3 = setInterval(() => { if (tab === 'map') drawSide(); }, 5000); let soon = 0; const later2 = () => { clearTimeout(soon); soon = setTimeout(refresh, 80); };
    ends.push(() => { clearInterval(T1); clearInterval(T2); clearInterval(T3); clearTimeout(soon); }, on('rig', r => { rig = r; drawRig(); }), on('cw', e => { light = e.light || light; drawRig(); }), on('contest', later2), on('qso.added', later2), on('qso.updated', later2), on('log.changed', later2));
    call('cw.status').then(r => { light = r.light; drawRig(); }).catch(() => {}); tick(); drawRig(); draw(); setTimeout(() => callI.focus(), 30);
  }
  load();
  return () => { dead = true; while (ends.length) ends.pop()(); offs.forEach(f => f()); };
}
