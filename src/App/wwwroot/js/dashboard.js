import { S, store, call, on, h, t, toast, bars, bandColor, bandBadge, fmtDate, fmtTime, modeOf, num, nav, BANDS, dist } from './core.js';
import { callPill } from './flags.js';

const tile = (n, label, sub) => h('div', { class: 'card tile' }, h('div', { class: 'num' }, n), h('div', { class: 'lbl' }, label), sub ? h('div', { class: 'sub' }, sub) : null);

const kv = items => h('div', { class: 'bars' }, items.map(([k, v, title]) => h('div', { class: 'bar', style: 'grid-template-columns:1fr auto', title: title || '' }, h('span', null, k), h('span', { class: 'v' }, v))));
const pct = (a, b) => b ? Math.round(a / b * 100) + '%' : '—';

/** Conferme per servizio, con la quota sul totale. */
function confCard(st) {
  const c = st.conf || {}, n = st.total;
  const row = (l, v, title) => h('div', { class: 'bar', title, style: 'grid-template-columns:72px 1fr 96px' }, h('span', null, l), h('div', { class: 'track' }, h('div', { class: 'fill', style: `width:${n ? Math.max(1, v / n * 100) : 0}%;background:var(--ok)` })), h('span', { class: 'v' }, `${num(v)} · ${pct(v, n)}`));
  return h('div', { class: 'card' }, h('h2', null, t('Conferme per servizio')), h('div', { class: 'bars dashconf' },
    row('LoTW', c.lotw || 0, 'Confermati su LoTW'), row('eQSL', c.eqsl || 0, 'Confermati su eQSL'), row('QRZ.com', c.qrz || 0, 'Confermati su QRZ.com'),
    row('Club Log', c.clublog || 0, "Presenti anche nel log dell'altra stazione su Club Log"), row(t('Cartacea'), c.paper || 0, 'QSL cartacee ricevute, segnate a mano')));
}

/** Paesi DXCC per banda: collegati e confermati. */
function dxccBandCard(st, order) {
  const l = (st.dxccByBand || []).slice().sort((a, b) => order.indexOf(a.k) - order.indexOf(b.k)), max = Math.max(1, ...l.map(x => x.w));
  return h('div', { class: 'card' }, h('h2', null, t('DXCC per banda')), l.length ? h('div', { class: 'bars' }, l.map(x => h('div', { class: 'bar', title: `${x.k}: ${x.w} paesi collegati, ${x.c} confermati`, style: 'grid-template-columns:64px 1fr 72px' },
    h('span', { class: 'mono' }, x.k), h('div', { class: 'track', style: 'position:relative' }, h('div', { class: 'fill', style: `width:${x.w / max * 100}%;background:${bandColor(x.k)};opacity:.35;position:absolute;inset:0 auto 0 0` }), h('div', { class: 'fill', style: `width:${x.c / max * 100}%;background:${bandColor(x.k)};position:absolute;inset:0 auto 0 0` })),
    h('span', { class: 'v' }, `${x.c}/${x.w}`)))) : h('div', { class: 'muted' }, '—'), h('div', { class: 'hint', style: 'margin-top:8px' }, 'confermati / collegati'));
}

const CONT = { EU: 'Europa', AS: 'Asia', NA: 'Nord America', SA: 'Sud America', AF: 'Africa', OC: 'Oceania', AN: 'Antartide' };
function contCard(st) {
  const l = (st.byCont || []).filter(x => CONT[x.k]).map(x => ({ k: x.k, n: x.n, label: t(CONT[x.k]) }));
  return h('div', { class: 'card' }, h('h2', null, t('Continenti')), l.length ? (() => { const mx = Math.max(1, ...l.map(x => x.n)); return h('div', { class: 'bars' }, l.map(x => h('div', { class: 'bar', style: 'grid-template-columns:110px 1fr 56px' },
    h('span', null, x.label), h('div', { class: 'track' }, h('div', { class: 'fill', style: `width:${Math.max(1, x.n / mx * 100)}%` })), h('span', { class: 'v' }, num(x.n))))); })() : h('div', { class: 'muted' }, '—'),
    h('div', { class: 'hint', style: 'margin-top:8px' }, `${l.length} continenti su 7`));
}

/** Anno in corso e record del log. */
function yearCard(st) {
  const y = new Date().getUTCFullYear(), nd = st.newDxccYear || [];
  return h('div', { class: 'card' }, h('h2', null, `${t('Anno')} ${y}`), kv([
    [t('QSO quest\'anno'), num(st.year || 0)], [t('QSO questo mese'), num(st.month || 0)],
    [t('Paesi nuovi quest\'anno'), num(nd.length), nd.map(x => `${x.country} (${fmtDate(x.date)})`).join('\n')],
    [t('Nominativi diversi'), num(st.calls || 0)], [t('Giorni di attività'), num(st.days || 0)],
    [t('Giorno migliore'), st.bestDay ? `${num(st.bestDay.n)} QSO · ${fmtDate(st.bestDay.date)}` : '—'], [t('Primo QSO'), st.first ? fmtDate(st.first) : '—']]),
    nd.length ? h('div', { class: 'hint', style: 'margin-top:8px' }, t('Ultimi paesi nuovi') + ': ' + nd.slice(0, 4).map(x => x.country).join(', ')) : null);
}

function farCard(st) {
  const l = st.farthest || [];
  return h('div', { class: 'card' }, h('h2', null, t('DX più lontani')), l.length ? h('table', { class: 'simple' }, h('tbody', null, l.map(x => h('tr', null,
    h('td', { html: callPill(x.call, x.dxcc, x.country) }), h('td', { class: 'mono' }, dist(x.km)), h('td', { html: bandBadge(x.band) }), h('td', null, x.mode), h('td', { class: 'muted' }, fmtDate(x.date))))))
    : h('div', { class: 'muted' }, S.settings.grid ? '—' : t('Scrivi il tuo locatore nelle Impostazioni')));
}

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
      h('div', { class: 'grid cols-3', style: 'margin-top:14px' }, confCard(st), dxccBandCard(st, order), contCard(st)),
      h('div', { class: 'grid cols-2', style: 'margin-top:14px' }, yearCard(st), farCard(st)),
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
