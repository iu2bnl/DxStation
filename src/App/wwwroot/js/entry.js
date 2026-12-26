import { S, call, on, h, t, toast, confirmDialog, field, select, BANDS, MODES, bandOf, bandBadge, fmtDate, fmtTime, modeOf, utcNow, num, dist } from './core.js';
import { loadQrzCard } from './qrzcard.js';
import { FIELD } from './fields.js';

// Ricorda banda, modo e frequenza tra un QSO e l'altro
const last = { band: '20m', mode: 'SSB', freq: '14.200' };

export default function (view, params = {}) {
  let timeLocked = false, checkSeq = 0, tm = null, callAt = 0, pwrMine = false; // pwrMine: potenza scritta a mano, la radio non la cambia
  const p = params || {}, hook = p.hooks || {};
  if (p.band) last.band = p.band;
  if (p.mode) last.mode = p.mode;
  if (p.freq) last.freq = p.freq;

  const f = {
    call: h('input', { class: 'call', placeholder: 'IK1ABC', autocomplete: 'off', spellcheck: 'false', value: p.call || '' }),
    date: h('input', { class: 'mono', maxlength: '8' }),
    time: h('input', { class: 'mono', maxlength: '6', oninput: () => { timeLocked = true; lockBtn.textContent = 'Ora attuale'; } }),
    band: select(BANDS.map(b => b[0]), last.band),
    freq: h('input', { class: 'mono', value: last.freq, inputmode: 'decimal' }),
    mode: select(MODES, last.mode),
    rstS: h('input', { class: 'mono' }), rstR: h('input', { class: 'mono' }),
    name: h('input'), qth: h('input'), grid: h('input', { class: 'mono', maxlength: '8', value: p.grid || '' }),
    pwr: h('input', { class: 'mono', value: S.settings.power || '', oninput: () => { pwrMine = true; } }),
    comment: h('input'),
  };
  // altri campi ADIF, in una sezione richiudibile
  const more = {}, MORE = ['address', 'email', 'state', 'cnty', 'iota', 'sota_ref', 'pota_ref', 'qsl_via', 'freq_rx', 'rx_pwr', 'prop_mode', 'sat_name', 'ant_az', 'ant_el', 'contest_id', 'stx', 'srx', 'stx_string', 'srx_string', 'my_rig', 'my_antenna', 'my_pota_ref', 'my_sota_ref', 'notes'];
  const KEEP = ['contest_id', 'my_rig', 'my_antenna', 'my_pota_ref', 'my_sota_ref', 'prop_mode', 'sat_name']; // restano da un QSO all'altro
  for (const k of MORE) more[k] = h('input', { class: FIELD[k].width <= 100 ? 'mono' : '', placeholder: k === 'my_rig' ? S.settings.rigName || '' : k === 'my_antenna' ? S.settings.antenna || '' : '' });
  const lockBtn = h('button', { class: 'small ghost', type: 'button', title: "Blocca l'ora di inizio del QSO oppure torna all'ora attuale",
    onclick: () => { timeLocked = !timeLocked; lockBtn.textContent = timeLocked ? 'Ora attuale' : 'Blocca ora'; tick(); } }, 'Blocca ora');
  const info = h('div', { class: 'card' });
  const card = h('div', { class: 'card hidden', style: 'margin-top:14px' });
  let cardTm = null, cardCall = '';
  const saveBtn = h('button', { class: 'primary', onclick: save }, t('Salva QSO'), ' ', h('kbd', null, 'Invio'));

  function defaultRst() {
    const v = ['CW', 'RTTY', 'PSK31'].includes(f.mode.value) ? '599' : ['FT8', 'FT4', 'FT2', 'JT65', 'JS8'].includes(f.mode.value) ? '-10' : '59';
    f.rstS.value = v; f.rstR.value = v;
  }
  function tick() {
    const n = utcNow();
    if (!timeLocked) { f.date.value = n.date; f.time.value = n.time; }
  }
  const clock = setInterval(tick, 1000);
  // nella pagina Radio banda, frequenza e modo seguono sempre la radio
  const RIG = { USB: 'SSB', LSB: 'SSB', CW: 'CW', CWR: 'CW', RTTY: 'RTTY', RTTYR: 'RTTY', AM: 'AM', AMN: 'AM', FM: 'FM', FMN: 'FM', PKTUSB: 'FT8' };
  const follow = r => {
    if (r && r.connected && r.powerSet > 0 && !pwrMine) f.pwr.value = String(r.powerSet);
    if (!(r && r.connected && r.freq > 0)) return; f.freq.value = r.freq.toFixed(p.embed ? 4 : 3); const b = bandOf(r.freq), m = p.embed && RIG[r.mode]; let again = false;
    if (b && f.band.value !== b) { f.band.value = b; again = true; }
    if (m && f.mode.value !== m) { f.mode.value = m; defaultRst(); again = true; } if (again && p.embed) { check(); if (hook.checked) hook.checked(); }
  };
  tick(); defaultRst();

  f.mode.addEventListener('change', () => { defaultRst(); check(); });
  f.band.addEventListener('change', () => {
    const b = BANDS.find(x => x[0] === f.band.value);
    if (b && bandOf(f.freq.value) !== b[0]) f.freq.value = b[3].toFixed(3);
    check();
  });
  f.freq.addEventListener('input', () => { const b = bandOf(f.freq.value); if (b) f.band.value = b; });
  f.freq.addEventListener('change', check);
  // inizio del QSO per il registratore: quando si scrive il nominativo
  f.call.addEventListener('input', () => { if (!f.call.value.trim()) callAt = 0; else if (!callAt) callAt = Date.now() / 1000; clearTimeout(tm); tm = setTimeout(check, 300); });
  f.grid.addEventListener('change', check);

  function clear() {
    for (const k of ['call', 'name', 'qth', 'grid', 'comment']) f[k].value = '';
    for (const k of MORE) if (!KEEP.includes(k)) more[k].value = '';
    timeLocked = false; lockBtn.textContent = 'Blocca ora'; callAt = 0; pwrMine = false;
    checkSeq++; clearTimeout(cardTm); cardCall = ''; card.replaceChildren(); card.classList.add('hidden');
    tick(); defaultRst(); renderInfo(null); f.call.focus(); if (p.embed) follow(S.rig);
  }

  function renderInfo(r, lookup) {
    if (!r) {
      info.replaceChildren(h('h2', null, 'Informazioni sulla stazione'),
        h('div', { class: 'muted' }, 'Scrivi un nominativo: qui compaiono paese, distanza, azimut e i collegamenti precedenti.'),
        h('div', { class: 'hint', style: 'margin-top:14px' }, h('kbd', null, 'Tab'), ' campo successivo · ', h('kbd', null, 'Invio'), ' salva · ', h('kbd', null, 'Esc'), ' pulisci'));
      return;
    }
    const w = r.worked, e = r.entity;
    const badges = [];
    if (w.callBandMode) badges.push(h('span', { class: 'badge err' }, 'Duplicato su questa banda e modo'));
    else if (w.call) badges.push(h('span', { class: 'badge info' }, t('Già collegato')));
    if (e && !w.dxcc) badges.push(h('span', { class: 'badge new' }, t('Nuovo paese!')));
    else if (e && !w.dxccBand) badges.push(h('span', { class: 'badge warn' }, t('Nuova banda')));
    else if (e && !w.dxccMode) badges.push(h('span', { class: 'badge warn' }, t('Nuovo modo')));
    if (!w.grid) badges.push(h('span', { class: 'badge info' }, t('Nuovo locatore')));
    info.replaceChildren(...[
      h('h2', null, r.call),
      h('div', { style: 'font-size:18px;font-weight:600;margin-bottom:8px' }, e ? e.name : 'Paese non riconosciuto'),
      h('div', { class: 'row', style: 'margin-bottom:12px' }, badges),
      e ? h('dl', { class: 'kv' },
        h('dt', null, 'Continente'), h('dd', null, e.cont), h('dt', null, 'Zona CQ / ITU'), h('dd', null, `${e.cq} / ${e.itu}`),
        h('dt', null, 'DXCC'), h('dd', null, e.dxcc),
        r.distanceKm != null ? [h('dt', null, t('Distanza')), h('dd', null, dist(r.distanceKm)),
          h('dt', null, t('Azimut')), h('dd', null, `${r.azimuth}° (via lunga ${r.azimuthLp}°)`)] : null,
        lookup && lookup.source ? [h('dt', null, 'Dati da'), h('dd', null, lookup.source)] : null) : null,
      r.previous.length ? h('div', { style: 'margin-top:14px' },
        h('h2', null, `Collegamenti precedenti (${r.previous.length})`),
        h('table', { class: 'simple' }, h('tbody', null, r.previous.map(q => h('tr', null,
          h('td', { class: 'mono' }, fmtDate(q.qso_date)), h('td', { class: 'mono' }, fmtTime(q.time_on)),
          h('td', { html: bandBadge(q.band) }), h('td', null, modeOf(q)), h('td', { class: 'mono' }, `${q.rst_sent || ''}/${q.rst_rcvd || ''}`)))))) : null].filter(Boolean));
  }

  async function check() {
    const c = f.call.value.trim().toUpperCase();
    const seq = ++checkSeq;
    if (c.length < 3) { if (hook.checked) hook.checked(); renderInfo(null); clearTimeout(cardTm); cardCall = ''; card.replaceChildren(); card.classList.add('hidden'); return; }
    card.classList.remove('hidden');
    try {
      const r = await call('qso.check', { call: c, band: f.band.value, mode: f.mode.value, grid: f.grid.value.trim() });
      if (seq !== checkSeq) return;
      renderInfo(r); if (hook.checked) hook.checked();
      // dati dal log precedente
      const prev = r.previous[0];
      if (prev) for (const [k, src] of [['name', 'name'], ['qth', 'qth'], ['grid', 'gridsquare']]) if (!f[k].value && prev[src]) f[k].value = prev[src];
      scheduleCard(c, seq);
    } catch (e) { /* controllo non riuscito: l'inserimento resta possibile */ }
  }

  // Scheda QRZ.com / HamQTH: parte dopo una breve pausa di scrittura, per non interrogare il servizio a ogni tasto
  function scheduleCard(c, seq) {
    clearTimeout(cardTm);
    if (c === cardCall) return;               // già mostrata per questo nominativo
    cardTm = setTimeout(async () => {
      if (seq !== checkSeq) return;
      cardCall = c;
      const lk = await loadQrzCard(card, c, () => cardCall === c);
      if (!lk || cardCall !== c) return;
      let filledGrid = false;
      if (!f.name.value && lk.name) f.name.value = lk.name;
      if (!f.qth.value && lk.qth) f.qth.value = lk.qth;
      for (const [k, v] of [['state', lk.state], ['iota', lk.iota], ['email', lk.email], ['qsl_via', lk.qslmgr]]) if (!more[k].value && v) more[k].value = v;
      if (!f.grid.value && lk.gridsquare) { f.grid.value = lk.gridsquare; filledGrid = true; }
      if (filledGrid) {
        // con il locatore distanza e azimut diventano precisi
        const r2 = await call('qso.check', { call: c, band: f.band.value, mode: f.mode.value, grid: f.grid.value.trim() }).catch(() => null);
        if (r2 && cardCall === c) renderInfo(r2, lk);
      }
    }, S.settings.lookup.provider === 'none' ? 0 : 650);
  }

  async function save(force) {
    const c = f.call.value.trim().toUpperCase();
    if (c.length < 3) { toast('Inserisci il nominativo', 'warn'); f.call.focus(); return; }
    if (!/^\d{8}$/.test(f.date.value) || !/^\d{4}(\d{2})?$/.test(f.time.value)) { toast('Data (AAAAMMGG) o ora UTC (HHMM) non valide', 'warn'); return; }
    const qso = {
      call: c, qso_date: f.date.value, time_on: f.time.value, band: f.band.value, freq: f.freq.value.replace(',', '.'), mode: f.mode.value,
      rst_sent: f.rstS.value, rst_rcvd: f.rstR.value, name: f.name.value, qth: f.qth.value, gridsquare: f.grid.value, tx_pwr: f.pwr.value, comment: f.comment.value,
    };
    for (const k of MORE) { const v = more[k].value.trim(); if (v) qso[k] = k === 'freq_rx' ? v.replace(',', '.') : v; }
    if (hook.fill) hook.fill(qso);
    saveBtn.disabled = true;
    try {
      const r = await call('qso.save', { qso, force: force === true ? 'true' : '', ...(hook.args ? hook.args(callAt) : {}) });
      if (r.duplicate) {
        if (await confirmDialog('QSO duplicato', `Hai già a log ${c} in ${qso.band} ${qso.mode} a quest'ora. Vuoi salvarlo comunque?`, 'Salva comunque')) return save(true);
        return;
      }
      last.band = qso.band; last.mode = qso.mode; last.freq = qso.freq;
      toast(r.rec ? `QSO con ${c} salvato, con la registrazione` : `QSO con ${c} salvato`, 'ok');
      clear(); if (hook.saved) hook.saved(r, qso);
    } catch (e) { toast(e.message, 'error'); }
    finally { saveBtn.disabled = false; }
  }

  const form = h('div', { class: 'card', onkeydown: e => {
    if (e.key === 'Enter' && e.target.tagName !== 'BUTTON') { e.preventDefault(); save(); }
    if (e.key === 'Escape') { e.preventDefault(); clear(); }
  } },
    p.embed ? null : h('h2', null, 'Inserimento manuale'),
    h('div', { class: 'form' },
      field(t('Nominativo'), f.call, 'c6'),
      field(h('span', { class: 'row' }, t('Data') + ' UTC'), f.date, 'c3'),
      field(h('span', { class: 'row', style: 'justify-content:space-between' }, 'Ora UTC'), f.time, 'c3'),
      field(t('Banda'), f.band, 'c3'), field(t('Frequenza (MHz)'), f.freq, 'c3'), field(t('Modo'), f.mode, 'c2'),
      field(t('RST dato'), f.rstS, 'c2'), field(t('RST ricevuto'), f.rstR, 'c2'),
      field(t('Nome'), f.name, 'c4'), field('QTH', f.qth, 'c4'), field(t('Locatore'), f.grid, 'c2'), field(t('Potenza (W)'), f.pwr, 'c2'),
      field(t('Commento'), f.comment, 'c12')),
    h('details', { class: 'qsec', style: 'margin-top:14px' }, h('summary', null, 'Altri campi'),
      h('div', { class: 'form', style: 'margin-top:8px' }, MORE.map(k => field(FIELD[k].label, more[k], k === 'address' || k === 'notes' ? 'c12' : ['email', 'qsl_via', 'my_rig', 'my_antenna'].includes(k) ? 'c6' : 'c3')))),
    h('div', { class: 'row', style: 'margin-top:16px' }, saveBtn, h('button', { onclick: clear }, t('Pulisci'), ' ', h('kbd', null, 'Esc')), lockBtn,
      h('span', { class: 'hint right' }, 'Data e ora sono sempre UTC')));

  view.append(h('div', { class: 'split' }, form, h('div', null, info, card)));
  renderInfo(null);
  if (p.embed) follow(S.rig); else { setTimeout(() => f.call.focus(), 30); if (S.rig && S.rig.connected && S.rig.powerSet > 0) f.pwr.value = String(S.rig.powerSet); }
  if (p.rstS) f.rstS.value = p.rstS; if (p.rstR) f.rstR.value = p.rstR;
  if (p.call) check();

  const offRig = on('rig', follow);
  const close = () => { checkSeq++; clearInterval(clock); clearTimeout(tm); clearTimeout(cardTm); offRig(); };
  /** Stazione scelta dal waterfall della pagina Radio. */
  close.pick = c => { if (f.call.value.trim().toUpperCase() !== c) { for (const k of ['name', 'qth', 'grid', 'comment']) f[k].value = ''; f.call.value = c; check(); } };
  /** Per la pagina CW: scrive il rapporto letto e fornisce i dati ai testi pronti. */
  close.put = (k, x) => { f[k].value = x; };
  close.get = () => ({ call: f.call.value.trim().toUpperCase(), rst: f.rstS.value.trim(), name: f.name.value.trim() });
  close.values = () => ({ call: f.call.value.trim().toUpperCase(), band: f.band.value, mode: f.mode.value });
  close.save = () => save();
  return close;
}
