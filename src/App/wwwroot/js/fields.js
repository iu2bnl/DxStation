import { h, esc, fmtDate, bandBadge, modeOf, dist } from './core.js';
import { callPill } from './flags.js';
import { field } from './core.js';

// Tutti i campi del log: gruppo → [campo ADIF, etichetta, larghezza della colonna]
const GROUPS = {
  'Collegamento': [['call', 'Nominativo', 138], ['qso_date', 'Data UTC', 92], ['time_on', 'Ora inizio', 72], ['qso_date_off', 'Data fine', 92], ['time_off', 'Ora fine', 72], ['band', 'Banda', 58], ['freq', 'Frequenza (MHz)', 92],
    ['band_rx', 'Banda RX', 70], ['freq_rx', 'Frequenza RX', 96], ['mode', 'Modo', 64], ['submode', 'Submode', 72], ['rst_sent', 'RST dato', 60], ['rst_rcvd', 'RST ricevuto', 60], ['tx_pwr', 'Potenza (W)', 70], ['rx_pwr', 'Potenza del corrispondente (W)', 70],
    ['prop_mode', 'Propagazione', 90], ['sat_name', 'Satellite', 90], ['qso_complete', 'QSO completo', 70], ['qso_random', 'QSO casuale', 70], ['comment', 'Commento', 190], ['notes', 'Note', 190]],
  'Corrispondente': [['name', 'Nome', 150], ['qth', 'QTH', 130], ['address', 'Indirizzo', 240], ['email', 'Email', 190], ['web', 'Sito web', 150], ['gridsquare', 'Locatore', 72], ['lat', 'Latitudine', 100], ['lon', 'Longitudine', 100], ['distance', 'Distanza', 84],
    ['ant_az', 'Azimut antenna', 70], ['ant_el', 'Elevazione antenna', 70], ['country', 'Paese', 170], ['dxcc', 'DXCC', 56], ['cont', 'Continente', 60], ['cqz', 'Zona CQ', 56], ['ituz', 'Zona ITU', 56], ['pfx', 'Prefisso WPX', 70],
    ['state', 'Stato / provincia', 70], ['cnty', 'Contea', 130], ['iota', 'IOTA', 72], ['sota_ref', 'SOTA', 90], ['pota_ref', 'POTA', 80], ['wwff_ref', 'WWFF', 90]],
  'QSL e servizi': [['lotw_qsl_sent', 'LoTW inviata', 60], ['lotw_qslsdate', 'LoTW data invio', 92], ['lotw_qsl_rcvd', 'LoTW ricevuta', 60], ['lotw_qslrdate', 'LoTW data ricezione', 92],
    ['eqsl_qsl_sent', 'eQSL inviata', 60], ['eqsl_qslsdate', 'eQSL data invio', 92], ['eqsl_qsl_rcvd', 'eQSL ricevuta', 60], ['eqsl_qslrdate', 'eQSL data ricezione', 92],
    ['qsl_sent', 'Cartacea inviata', 60], ['qslsdate', 'Cartacea data invio', 92], ['qsl_sent_via', 'Cartacea inviata via', 60], ['qsl_rcvd', 'Cartacea ricevuta', 60], ['qslrdate', 'Cartacea data ricezione', 92], ['qsl_rcvd_via', 'Cartacea ricevuta via', 60],
    ['qsl_via', 'QSL manager / via', 150], ['qslmsg', 'Messaggio QSL', 170],
    ['qrzcom_qso_upload_status', 'QRZ.com inviata', 60], ['qrzcom_qso_upload_date', 'QRZ.com data invio', 92], ['app_qrzlog_status', 'QRZ.com confermata', 60], ['app_qrzlog_qsldate', 'QRZ.com data conferma', 92], ['qrzcom_qso_download_status', 'QRZ.com scaricato', 60], ['qrzcom_qso_download_date', 'QRZ.com data scarico', 92], ['clublog_qso_upload_status', 'Club Log caricato', 60], ['clublog_qso_upload_date', 'Club Log data', 92],
    ['hrdlog_qso_upload_status', 'HRDLog caricato', 60], ['hrdlog_qso_upload_date', 'HRDLog data', 92], ['hamqth_qso_upload_status', 'HamQTH caricato', 60], ['hamqth_qso_upload_date', 'HamQTH data', 92]],
  'La mia stazione': [['station_callsign', 'Nominativo di stazione', 90], ['operator', 'Operatore', 90], ['my_name', 'Mio nome', 130], ['my_street', 'Mia via', 150], ['my_postal_code', 'Mio CAP', 64], ['my_city', 'Mia città', 120], ['my_cnty', 'Mia contea', 80], ['my_state', 'Mia provincia', 60],
    ['my_country', 'Mio paese', 100], ['my_dxcc', 'Mio DXCC', 56], ['my_gridsquare', 'Mio locatore', 72], ['my_lat', 'Mia latitudine', 100], ['my_lon', 'Mia longitudine', 100], ['my_cq_zone', 'Mia zona CQ', 56], ['my_itu_zone', 'Mia zona ITU', 56],
    ['my_rig', 'Mia radio', 110], ['my_antenna', 'Mia antenna', 130], ['my_iota', 'Mio IOTA', 72], ['my_sota_ref', 'Mio SOTA', 90], ['my_pota_ref', 'Mio POTA', 80]],
  'Sole e contest': [['sfi', 'Flusso solare (SFI)', 56], ['a_index', 'Indice A', 56], ['k_index', 'Indice K', 56], ['contest_id', 'Contest (CONTEST_ID)', 120], ['stx', 'Progressivo dato', 70], ['stx_string', 'Scambio dato', 100], ['srx', 'Progressivo ricevuto', 70], ['srx_string', 'Scambio ricevuto', 100]],
};
export const FIELD = Object.fromEntries(Object.values(GROUPS).flat().map(f => [f[0], { label: f[1], width: f[2] }]));
export const FIELD_GROUPS = GROUPS;
const HIDDEN = new Set(['id', 'ts', 'source', 'extra', 'app_l4ong_qso_award_references', 'app_l4ong_qso_confirmations']);
export const otherKeys = q => Object.keys(q).filter(k => !FIELD[k] && !HIDDEN.has(k)).sort();
const YN = k => /(_qsl_sent|_qsl_rcvd|^qsl_sent|^qsl_rcvd|_upload_status|_download_status)$/.test(k) || k === 'qso_complete' || k === 'qso_random';

/** Stato di conferma su QRZ.com: C lo dichiara QRZ; "scaricato" (download_status) non è una conferma. */
const QRZST = { C: 'Sì', N: 'No' };
export const qrzOk = q => q.app_qrzlog_status === 'C';
// cartacea: QSL_RCVD con via E è una conferma elettronica (eQSL) salvata da altri programmi, non una cartolina
export const paperOk = q => q.qsl_rcvd === 'Y' && String(q.qsl_rcvd_via || '').toUpperCase() !== 'E';
// Club Log: confermato quando il QSO è anche nel log dell'altra stazione
export const clublogOk = q => q.app_dxstation_clublog_match === 'Y';

const VIA = { B: 'bureau', D: 'diretta', E: 'elettronica', M: 'manager' };
/** Valore leggibile di un campo ('' se non dice nulla). */
export function show(k, v) {
  if (v == null || v === '') return '';
  if (/date$|^qso_date/.test(k)) return fmtDate(v);
  if (k === 'time_on' || k === 'time_off') return v.length >= 4 ? `${v.slice(0, 2)}:${v.slice(2, 4)}${v.length >= 6 ? ':' + v.slice(4, 6) : ''}` : v;
  if (/^(my_)?(lat|lon)$/.test(k)) { const m = /^([NSEW])(\d+) ([\d.]+)$/.exec(v); return !m ? v : +m[2] + +m[3] ? `${+m[2]}° ${(+m[3]).toFixed(2)}′ ${m[1]}` : ''; }
  if (k === 'distance') return isFinite(+v) ? dist(+v) : v;
  if (/(sent|rcvd)_via$/.test(k) && VIA[v]) return VIA[v];
  if (k === 'app_qrzlog_status') return QRZST[v] || v;
  if (YN(k)) return { Y: 'Sì', N: 'No', R: 'Richiesta', Q: 'In coda', I: 'Ignora', M: 'Modificato' }[v] || v;
  return v;
}

/** Nome dei diplomi riconosciuti fra quelli scritti da Log4OM. */
export const AWARD = { WPX: 'Prefissi WPX', VUCC: 'Locatori VUCC', 'USA-CA': 'Contee USA', IOTA: 'Isole IOTA', MARATHON: 'CQ DX Marathon', WAE: 'Worked All Europe', WAS: 'Stati USA', WAZ: 'Zone CQ', WITUZ: 'Zone ITU', WAC: 'Continenti', WAIP: 'Province italiane', JCC: 'Città giapponesi', WCA: 'Castelli', POTA: 'Parchi POTA', DXCC: 'Paesi DXCC', DXCC_QSL: 'Paesi DXCC (QSL)' };
/** Diplomi che DxStation ricava dai campi del QSO: gli altri si indicano a mano. */
const AUTO = new Set(['DXCC', 'DXCC_QSL', 'WAZ', 'WITUZ', 'WAC', 'WPX', 'VUCC', 'FFMA', 'WAS', 'USA-CA', 'WUST', 'WAE', 'IARUR1', 'CDM', 'CCC', 'MARATHON', 'ELK']);
function awardRefs(q) { try { return JSON.parse(q.app_l4ong_qso_award_references || '[]').filter(a => a.AC && a.R); } catch { return []; } }

const L4 = 'app_l4ong_qso_award_references', rawRefs = s => { try { const a = JSON.parse(s || '[]'); return Array.isArray(a) ? a : []; } catch { return null; } };
/** "IIA:MN-001; WCA:I-00001" → [[diploma, riferimento]…]; null se non si capisce. */
export function parseRefs(text) {
  const out = []; for (const p of text.split(/[;\n]/).map(x => x.trim()).filter(Boolean)) { const m = /^([A-Za-z0-9_-]+)\s*:\s*(.+)$/.exec(p); if (!m) return null; for (const r of m[2].split(',')) if (r.trim()) out.push([m[1].toUpperCase(), r.trim().toUpperCase()]); }
  return out;
}
/** Scheda "Diplomi" di un QSO: riferimenti calcolati e, modificabili, quelli indicati a mano. */
export function awardPage(q) {
  const all = rawRefs(q[L4]), mine = (all || []).filter(a => a.AC && a.R && !AUTO.has(a.AC)), auto = (all || []).filter(a => a.AC && AUTO.has(a.AC));
  const first = mine.map(a => `${a.AC}:${a.R}`).join('; '), el = h('textarea', { rows: 3, class: 'mono', value: first, placeholder: 'IIA:MN-001; WCA:I-00001; DDFM:DDFM-75' });
  return {
    el: h('div', null, field('Riferimenti (diploma:riferimento, separati da punto e virgola)', el), h('div', { class: 'hint', style: 'margin:8px 0 14px' }, 'Serve per i diplomi che non si ricavano dal QSO: isole, fari, castelli, distretti. Per IOTA, SOTA, POTA e WWFF bastano i campi del corrispondente.'),
      auto.length ? h('dl', { class: 'kv' }, auto.map(a => [h('dt', null, a.AC), h('dd', null, a.R)])) : null),
    value() {
      if (all === null || el.value.trim() === first) return q[L4] || ''; const want = parseRefs(el.value); if (!want) return null;
      const keep = all.filter(a => !mine.includes(a) || want.some(w => w[0] === a.AC && w[1] === String(a.R).toUpperCase()));
      const l = [...keep, ...want.filter(w => !keep.some(a => a.AC === w[0] && String(a.R).toUpperCase() === w[1])).map(w => ({ AC: w[0], R: w[1] }))]; return l.length ? JSON.stringify(l) : '';
    },
  };
}

const SERVICES = [['LoTW', 'lotw_qsl_sent', 'lotw_qslsdate', 'lotw_qsl_rcvd', 'lotw_qslrdate'], ['eQSL', 'eqsl_qsl_sent', 'eqsl_qslsdate', 'eqsl_qsl_rcvd', 'eqsl_qslrdate'], ['Cartacea', 'qsl_sent', 'qslsdate', 'qsl_rcvd', 'qslrdate'],
  ['QRZ.com', 'qrzcom_qso_upload_status', 'qrzcom_qso_upload_date', 'app_qrzlog_status', 'app_qrzlog_qsldate'], ['Club Log', 'clublog_qso_upload_status', 'clublog_qso_upload_date', 'app_dxstation_clublog_match', ''], ['HRDLog', 'hrdlog_qso_upload_status', 'hrdlog_qso_upload_date'], ['HamQTH', 'hamqth_qso_upload_status', 'hamqth_qso_upload_date']];
const OPEN = 'dxstation.details', OPEN0 = ['Collegamento', 'Corrispondente', 'QSL e servizi'];
let open; try { open = new Set(JSON.parse(localStorage.getItem(OPEN)) || OPEN0); } catch { open = new Set(OPEN0); }

/** Tutti i dati di un QSO, in sezioni richiudibili. */
export function details(q) {
  const box = (title, body) => {
    const d = h('details', { class: 'qsec' }, h('summary', null, title), body); d.open = open.has(title);
    d.addEventListener('toggle', () => { open[d.open ? 'add' : 'delete'](title); try { localStorage.setItem(OPEN, JSON.stringify([...open])); } catch { } });
    return d;
  };
  const list = items => h('dl', { class: 'kv' }, items.map(([k, v]) => [h('dt', null, k), h('dd', null, v)]));
  const out = [];
  for (const [g, fs] of Object.entries(GROUPS)) {
    if (g === 'QSL e servizi') {
      const yes = s => s === 'qsl_rcvd' ? paperOk(q) : q[s] === 'Y' || s === 'app_qrzlog_status' && qrzOk(q);
      const td = (s, d) => h('td', { class: yes(s) ? 'yes' : '' }, yes(s) ? (q[d] ? fmtDate(q[d]) : 'Sì') : q[s] ? show(s, q[s]) : '—');
      const rows = SERVICES.filter(s => q[s[1]] || q[s[3]] || ['LoTW', 'eQSL', 'QRZ.com'].includes(s[0])).map(s => h('tr', null, h('td', null, s[0]), td(s[1], s[2]), s[3] ? td(s[3], s[4]) : h('td')));
      const rest = ['qsl_via', 'qslmsg', 'qsl_sent_via', 'qsl_rcvd_via'].filter(k => q[k] && !(k === 'qsl_sent_via' && q.qsl_sent !== 'Y') && !(k === 'qsl_rcvd_via' && q.qsl_rcvd !== 'Y')).map(k => [FIELD[k].label, show(k, q[k])]);
      const parts = [];
      if (rows.length) parts.push(h('table', { class: 'qsltab' }, h('thead', null, h('tr', null, ['', 'Inviata', 'Ricevuta'].map(x => h('th', null, x)))), h('tbody', null, rows)));
      if (rest.length) parts.push(list(rest));
      if (parts.length) out.push(box(g, parts));
      continue;
    }
    const items = fs.map(([k, l]) => [l, show(k, q[k])]).filter(x => x[1]); if (items.length) out.push(box(g, list(items)));
  }
  const refs = awardRefs(q).filter(a => a.AC !== 'DXCC_QSL');
  if (refs.length) out.push(box('Diplomi', list(refs.map(a => [a.AC, a.R + (a.S === 'CONFIRMED' ? ' ✓' : '')]))));
  const other = otherKeys(q); if (other.length) out.push(box('Altri campi', list(other.map(k => [k.toUpperCase(), q[k]]))));
  return h('div', { class: 'qdetails' }, out);
}

/** Campo di modifica: scelta per i sì/no, testo per gli altri. */
export function input(k, q) {
  const v = q[k] || '';
  if (k === 'app_qrzlog_status') return h('select', { value: v }, [['', '—'], ['C', 'Sì'], ['N', 'No']].map(x => h('option', { value: x[0] }, x[1])));
  if (YN(k)) {
    const o = [['', '—'], ['Y', 'Sì'], ['N', 'No']]; if (v && !'YN'.includes(v)) o.push([v, show(k, v)]);
    return h('select', { value: v }, o.map(x => h('option', { value: x[0] }, x[1])));
  }
  return h('input', { class: FIELD[k].width <= 100 ? 'mono' : '', value: v });
}

// ---------- colonne della tabella ----------
const COLKEY = 'dxstation.columns', SPECIAL = { _mode: 64, _qsl: 136 };
const DEFAULT = ['qso_date', 'time_on', 'call', 'band', '_mode', 'freq', 'rst_sent', 'rst_rcvd', 'name', 'gridsquare', 'country', '_qsl'];
const SHORT = { time_on: 'UTC', freq: 'MHz', rst_sent: 'Dato', rst_rcvd: 'Ric.' };
const okCols = l => Array.isArray(l) ? l.filter((k, i) => (FIELD[k] || SPECIAL[k]) && l.indexOf(k) === i) : [];
let cols; try { cols = okCols(JSON.parse(localStorage.getItem(COLKEY))); } catch { cols = []; }
// fino alla 2.9.1 la colonna "QRZ.com ricevuta" mostrava lo scarico al posto della conferma: si passa una volta sola a quella giusta
try {
  if (!localStorage.getItem(COLKEY + '.qrz')) {
    cols = okCols(cols.map(k => ({ qrzcom_qso_download_status: 'app_qrzlog_status', qrzcom_qso_download_date: 'app_qrzlog_qsldate' })[k] || k));
    if (cols.length) localStorage.setItem(COLKEY, JSON.stringify(cols)); localStorage.setItem(COLKEY + '.qrz', '1');
  }
} catch { }
if (!cols.length) cols = [...DEFAULT];
export const colLabel = (k, full) => k === '_mode' ? (full ? 'Modo (FT8, FT4, SSB…)' : 'Modo') : k === '_qsl' ? (full ? 'QSL (riassunto)' : 'QSL') : full ? FIELD[k].label : SHORT[k] || FIELD[k].label;
export const columns = {
  get: () => cols, defaults: () => [...DEFAULT],
  all: () => [['Riassunti', ['_mode', '_qsl']], ...Object.entries(GROUPS).map(([g, f]) => [g, f.map(x => x[0])])],
  set(l) { cols = okCols(l); if (!cols.length) cols = [...DEFAULT]; try { localStorage.setItem(COLKEY, JSON.stringify(cols)); } catch { } },
};
const width = k => SPECIAL[k] || (k === 'time_on' ? 50 : k === 'freq' ? 84 : k === 'rst_sent' || k === 'rst_rcvd' ? 48 : k === 'name' ? 90 : k === 'country' ? 110 : FIELD[k].width);
const wide = k => k === 'name' || k === 'country' || (!SPECIAL[k] && k !== 'call' && width(k) >= 120);
export const template = () => cols.map(k => wide(k) ? `minmax(${width(k)}px,${width(k)}fr)` : width(k) + 'px').join(' ');
export const tableWidth = () => cols.reduce((a, k) => a + width(k) + 10, 22);
export function cell(k, q, qsl) {
  if (k === 'call') return callPill(q.call, q.dxcc, q.country);
  if (k === 'band' || k === 'band_rx') return bandBadge(q[k]);
  if (k === '_mode') return esc(modeOf(q));
  if (k === '_qsl') return qsl(q);
  if (k === 'freq') return q.freq ? Number(q.freq).toFixed(3) : '';
  if (k === 'time_on') return esc(show(k, q[k]).slice(0, 5));
  return YN(k) ? (q[k] === 'Y' ? '<b class="yes">✓</b>' : q[k] && q[k] !== 'N' ? esc(show(k, q[k])) : '') : esc(show(k, q[k]));
}
