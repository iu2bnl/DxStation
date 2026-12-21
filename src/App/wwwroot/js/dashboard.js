import { S, store, call, on, h, t, toast, bars, bandColor, bandBadge, fmtDate, fmtTime, modeOf, num, nav, BANDS } from './core.js';
import { callPill } from './flags.js';

const tile = (n, label, sub) => h('div', { class: 'card tile' }, h('div', { class: 'num' }, n), h('div', { class: 'lbl' }, label), sub ? h('div', { class: 'sub' }, sub) : null);

function rxCard() {
  const o = S.own;
  return h('div', { class: 'card' }, h('h2', null, 'FT8-FT4-FT2'),
    h('div', { class: 'row', style: 'margin-bottom:8px' }, h('span', { class: 'dot ' + (o.tx ? 'tx' : o.alive ? 'ok' : '') }), h('b', null, o.alive ? 'In ricezione' : 'Ricevitore fermo'),
      h('span', { class: 'mono freq right' }, `${o.dialMHz.toFixed(3)} MHz`), h('span', { html: bandBadge(o.band) }), h('span', { class: 'badge' }, o.mode || '—')),
    h('div', { class: 'row', style: 'margin-top:6px' }, h('span', { class: 'muted' }, `${store.decodes.length} decodifiche ricevute`),
      h('button', { class: 'small right', onclick: () => nav('rx') }, 'FT8-FT4-FT2'), h('button', { class: 'small', onclick: () => nav('map') }, t('Mappa'))));
}

export default function (view) {
  let disposed = false;
  async function load() {
    let st, recent;
    try { [st, recent] = await Promise.all([call('stats'), call('qso.list', { limit: 8, offset: 0 })]); }
    catch (e) { toast(e.message, 'error'); return; }
    if (disposed) return;
    const order = BANDS.map(b => b[0]);
    const byBand = st.byBand.slice().sort((a, b) => order.indexOf(a.k) - order.indexOf(b.k)).map(x => ({ ...x, color: bandColor(x.k) }));
    const months = st.byMonth, maxM = Math.max(1, ...months.map(m => m.n));
    view.replaceChildren(
      h('div', { class: 'grid cols-4' },
        tile(num(st.total), t('QSO totali'), `${num(st.confirmed)} ${t('confermati')}`),
        tile(num(st.dxccWorked), t('Paesi DXCC collegati'), `${num(st.dxccConfirmed)} ${t('confermati')}`),
        tile(num(st.grids), t('Locatori collegati'), `${num(st.cqz)} zone CQ su 40`),
        tile(num(st.today), t('QSO oggi'), 'giornata UTC')),
      h('div', { class: 'grid cols-2', style: 'margin-top:14px' },
        rxCard(),
        h('div', { class: 'card' }, h('h2', null, t('Ultimi 12 mesi')),
          months.length ? h('div', { class: 'cols-chart' }, months.map(m => h('div', { class: 'col', title: `${m.k.slice(0, 4)}-${m.k.slice(4)}: ${m.n} QSO` },
            h('b', null, m.n), h('i', { style: `height:${Math.max(2, m.n / maxM * 100)}%` }), h('span', null, m.k.slice(4) + '/' + m.k.slice(2, 4)))))
            : h('div', { class: 'muted' }, 'Nessun QSO negli ultimi 12 mesi'))),
      h('div', { class: 'grid cols-3', style: 'margin-top:14px' },
        h('div', { class: 'card' }, h('h2', null, t('QSO per banda')), byBand.length ? bars(byBand) : h('div', { class: 'muted' }, '—')),
        h('div', { class: 'card' }, h('h2', null, t('QSO per modo')), st.byMode.length ? bars(st.byMode.slice(0, 10)) : h('div', { class: 'muted' }, '—')),
        h('div', { class: 'card' }, h('h2', null, t('Paesi più collegati')), st.topCountries.length
          ? h('div', { class: 'bars' }, st.topCountries.map(c => h('div', { class: 'bar', style: 'grid-template-columns:1fr 56px' }, h('span', null, c.k), h('span', { class: 'v' }, num(c.n)))))
          : h('div', { class: 'muted' }, '—'))),
      h('div', { class: 'card', style: 'margin-top:14px' },
        h('div', { class: 'row' }, h('h2', { style: 'margin:0' }, t('Ultimi QSO')), h('button', { class: 'small right', onclick: () => nav('log') }, 'Apri il log')),
        recent.rows.length ? h('table', { class: 'simple', style: 'margin-top:10px' },
          h('thead', null, h('tr', null, [t('Data'), 'UTC', t('Nominativo'), t('Banda'), t('Modo'), t('Paese'), t('Locatore')].map(x => h('th', null, x)))),
          h('tbody', null, recent.rows.map(q => h('tr', null,
            h('td', { class: 'mono' }, fmtDate(q.qso_date)), h('td', { class: 'mono utc' }, fmtTime(q.time_on)), h('td', { html: callPill(q.call, q.dxcc, q.country) }),
            h('td', { html: bandBadge(q.band) }), h('td', null, modeOf(q)), h('td', null, q.country || ''), h('td', { class: 'mono' }, q.gridsquare || '')))))
          : h('div', { class: 'empty' }, h('b', null, t('Nessun QSO nel log')), 'Comincia da ',
            h('button', { class: 'small', onclick: () => nav('entry') }, t('Nuovo QSO')), ' oppure importa il tuo log da ',
            h('button', { class: 'small', onclick: () => nav('log') }, t('Log')))));
  }
  let tm = 0;
  const later = () => { clearTimeout(tm); tm = setTimeout(load, 400); };
  const offs = ['qso.added', 'qso.updated', 'log.changed', 'udp'].map(ev => on(ev, later));
  load();
  return () => { disposed = true; clearTimeout(tm); offs.forEach(f => f()); };
}
