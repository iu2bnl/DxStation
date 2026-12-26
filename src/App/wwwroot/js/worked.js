import { h, t, bandBadge, fmtDate, fmtTime, modeOf, BANDS } from './core.js';

// QSO già fatti con una stazione: griglia banda × modo (collegato / confermato) ed elenco degli ultimi.
// La usano Livestream e Nuovo QSO.
const ROWS = [['PHONE', 'Fonia'], ['CW', 'CW'], ['DATA', 'Digitali']];
const RARE = ['2190m', '630m', '1.25m', '33cm', '13cm', '9cm', '6cm', '3cm']; // mai in griglia
const HF = ['160m', '80m', '40m', '30m', '20m', '17m', '15m', '12m', '10m', '6m']; // sempre in griglia, le altre solo se collegate
export const kind = m => { m = String(m || '').toUpperCase(); return ['SSB', 'USB', 'LSB', 'AM', 'FM', 'PHONE'].includes(m) ? 'PHONE' : m === 'CW' ? 'CW' : 'DATA'; };
export const conf = q => q.lotw_qsl_rcvd === 'Y' || q.eqsl_qsl_rcvd === 'Y' || q.qsl_rcvd === 'Y' || q.app_qrzlog_status === 'C';

/** «3 QSO · 3 confermati» */
export const workedCount = qsos => `${qsos.length} QSO · ${qsos.filter(conf).length} confermati`;

/** Griglia banda × modo con la legenda sotto. */
export function workedMatrix(qsos) {
  const used = BANDS.map(b => b[0]).filter(b => !RARE.includes(b) && (HF.includes(b) || qsos.some(q => q.band === b)));
  const cellOf = (b, k) => { const l = qsos.filter(q => q.band === b && kind(modeOf(q)) === k); return !l.length ? '' : l.some(conf) ? 'c' : 'w'; };
  return [
    h('table', { class: 'lsmatrix' }, h('thead', null, h('tr', null, h('th'), used.map(b => h('th', null, b.replace('m', ''))))),
      h('tbody', null, ROWS.map(([k, l]) => h('tr', null, h('th', null, t(l)), used.map(b => { const s = cellOf(b, k); return h('td', { class: s, title: `${b} ${t(l)}: ${s === 'c' ? 'confermato' : s === 'w' ? 'collegato, non confermato' : 'non collegato'}` }); }))))),
    h('div', { class: 'row lslegend' }, h('span', { class: 'w' }), t('collegato'), h('span', { class: 'c' }), t('confermato')),
  ];
}

/** Gli ultimi QSO: data, ora, banda, modo e conferma; i rapporti nel suggerimento della riga. */
export function workedList(qsos, n = 12) {
  return h('table', { class: 'simple', style: 'margin-top:10px' }, h('tbody', null, qsos.slice(0, n).map(q => h('tr', { title: q.rst_sent || q.rst_rcvd ? `Rapporti dato/ricevuto: ${q.rst_sent || '—'} / ${q.rst_rcvd || '—'}` : '' },
    h('td', { class: 'mono' }, fmtDate(q.qso_date)), h('td', { class: 'mono utc' }, fmtTime(q.time_on)), h('td', { html: bandBadge(q.band) }), h('td', null, modeOf(q)),
    h('td', { class: conf(q) ? 'yes' : 'muted' }, conf(q) ? '✓' : '—')))));
}
