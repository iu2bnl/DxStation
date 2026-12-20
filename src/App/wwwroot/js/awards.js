// Diplomi: riepilogo di tutti, dettaglio di ciascuno, matrici DXCC, WAZ e WAS.
import { S, call, on, h, t, toast, num, select, BANDS, nav } from './core.js';
import { ext } from './dxcommon.js';
import { refreshLog } from './logrefresh.js';

const US_STATES = 'AL AK AZ AR CA CO CT DE FL GA HI ID IL IN IA KS KY LA ME MD MA MI MN MS MO MT NE NV NH NJ NM NY NC ND OH OK OR PA RI SC SD TN TX UT VT VA WA WV WI WY'.split(' ');
const MAP = { 'USA-CA': 'us', WAIP: 'it', WAJA: 'jp', IOTA: 'refs', POTA: 'refs', SOTA: 'refs', IIA: 'refs', WAIL: 'refs', DLI: 'refs', WWFF: 'refs', WCA: 'refs' };
let tab = 'all', code = '', onlyMine = true;

export default function (view, params) {
  if (params && params.code) { tab = 'one'; code = params.code; delete params.code; }
  let data = null, list = null, dead = false, my = 0;
  const body = h('div'), tabs = h('div', { class: 'tabs' }); view.append(tabs, body);
  const fail = e => toast(e.message, 'error'), wait = () => body.replaceChildren(h('div', { class: 'muted' }, 'Caricamento…'));
  const countOf = (o, v) => Object.values(o).filter(x => !v || x === v).length;
  const tile = (n, l, c) => h('div', { class: 'card tile', style: 'min-width:170px' }, h('div', { class: 'num', style: c ? 'color:' + c : '' }, n), h('div', { class: 'lbl' }, l));
  const summary = (worked, confirmed, total) => h('div', { class: 'row', style: 'margin-bottom:14px' }, tile(total ? `${num(worked)}/${num(total)}` : num(worked), 'collegati'), tile(total ? `${num(confirmed)}/${num(total)}` : num(confirmed), 'confermati', 'var(--ok)'),
    h('div', { class: 'legend' }, h('span', null, h('i', { style: 'background:var(--warn)' }), 'collegato'), h('span', null, h('i', { style: 'background:var(--ok)' }), 'confermato (LoTW, eQSL o cartacea)')));
  const open = c => { if (c === 'MARATHON') { nav('marathon'); return; } tab = c === 'WAZ' ? 'waz' : c === 'WAS' ? 'was' : 'one'; code = c; draw(); };

  function all() {
    const rows = list.filter(a => !onlyMine || a.worked || a.auto), cb = h('input', { type: 'checkbox', onchange: () => { onlyMine = cb.checked; draw(); } }); cb.checked = onlyMine;
    body.replaceChildren(h('div', { class: 'row', style: 'margin-bottom:12px' }, h('button', { class: 'primary', onclick: () => refreshLog() }, 'Aggiorna i dati del log'), h('label', { class: 'chk' }, cb, 'Nascondi quelli senza QSO'), h('span', { class: 'hint' }, 'Premi un diploma per vedere i riferimenti.')),
      h('div', { class: 'awardgrid' }, rows.map(a => h('button', { class: 'card award' + (a.worked ? '' : ' zero'), onclick: () => open(a.code) }, h('div', { class: 'row' }, h('b', null, a.code), h('span', { class: 'right mono' }, a.total ? `${num(a.worked)}/${num(a.total)}` : num(a.worked))), h('div', { class: 'muted nm' }, a.name),
        h('div', { class: 'prog' }, a.total ? [h('i', { style: `width:${Math.min(100, 100 * a.worked / a.total)}%;background:var(--warn)` }), h('i', { style: `width:${Math.min(100, 100 * a.confirmed / a.total)}%;background:var(--ok)` })] : h('i', { style: `width:${a.worked ? 100 * a.confirmed / a.worked : 0}%;background:var(--ok)` })),
        h('small', { class: 'muted' }, a.code === 'MARATHON' ? `${num(a.qsos)} QSO nell'anno` : `${num(a.confirmed)} confermati · ${num(a.qsos)} QSO`, a.auto ? '' : ' · riferimento da indicare')))));
  }
  async function one() {
    const id = ++my; wait(); let d; try { d = await call('award.refs', { code }); } catch (e) { fail(e); return; } if (dead || id !== my || tab !== 'one') return;
    const q = h('input', { type: 'search', placeholder: 'Cerca riferimento, nome o nominativo' }), st = select([['', 'Tutti'], ['c', 'Confermati'], ['w', 'Da confermare']], ''), box = h('div'); q.oninput = st.onchange = rows;
    const hasG = d.refs.some(r => r.g && r.g !== r.name && !/^\d+$/.test(r.g));
    function rows() {
      const f = q.value.trim().toUpperCase(), l = d.refs.filter(r => (!st.value || r.conf === (st.value === 'c')) && (!f || `${r.r} ${r.name} ${r.g} ${r.calls}`.toUpperCase().includes(f)));
      box.replaceChildren(l.length ? h('table', { class: 'simple' }, h('thead', null, h('tr', null, ['Riferimento', 'Nome', hasG ? 'Gruppo' : null, 'QSO', 'Bande', 'Conferma', 'Nominativi', 'Ultimo'].filter(Boolean).map(x => h('th', null, x)))), h('tbody', null, l.slice(0, 1500).map(r => h('tr', null, h('td', null, h('span', { class: r.conf ? 'cell-c' : 'cell-w' }, r.r)), h('td', null, r.name), hasG ? h('td', null, /^\d+$/.test(r.g) ? '' : r.g) : null, h('td', { class: 'mono' }, r.qsos),
        h('td', { class: 'mono' }, r.bands.split(' ').map(b => h('span', { class: r.okBands.split(' ').includes(b) ? 'yes' : 'muted' }, b + ' '))), h('td', null, [['L', 'LoTW'], ['Q', 'Cartacea'], ['E', 'eQSL']].filter(x => r.by.includes(x[0])).map(x => x[1]).join(', ') || (r.conf ? 'Log4OM' : '—')), h('td', { class: 'mono calls', title: r.calls }, r.calls), h('td', { class: 'mono' }, r.last)))))
        : h('div', { class: 'empty' }, h('b', null, 'Ancora niente'), d.auto ? 'Nessun QSO vale per questo diploma.' : 'Questo diploma non si ricava dal nominativo: scrivi il riferimento nel QSO (Log › Modifica › Diplomi), per esempio ' + d.code + ':…'));
    }
    rows();
    body.replaceChildren(h('div', { class: 'row', style: 'margin-bottom:12px' }, h('button', { onclick: () => { tab = 'all'; draw(); } }, '← Tutti i diplomi'), h('h2', { style: 'margin:0' }, `${d.code} · `, h('span', null, d.name)), d.url ? h('span', { class: 'hint' }, ext(d.url, 'Sito del diploma')) : null, d.bandsOnly ? h('span', { class: 'badge info', title: 'Contano solo queste bande' }, d.bandsOnly === '6m' ? 'solo 6m' : 'solo ' + d.bandsOnly) : null, MAP[d.code] ? h('button', { class: 'small', onclick: () => nav('awardmaps', { set: MAP[d.code] }) }, 'Mostra sulla mappa') : null),
      summary(d.refs.length, d.refs.filter(r => r.conf).length, d.total), h('div', { class: 'card' }, h('div', { class: 'row', style: 'margin-bottom:8px' }, q, st), h('div', { style: 'overflow:auto' }, box)));
  }
  function draw() {
    tabs.replaceChildren(...[['all', 'Tutti i diplomi'], ['dxcc', 'DXCC'], ['waz', 'WAZ'], ['was', 'WAS']].map(([k, l]) => h('button', { class: tab === k || (k === 'all' && tab === 'one') ? 'active' : '', onclick: () => { tab = k; draw(); } }, l)));
    if (tab === 'one') { one(); return; }
    if (tab === 'all') { if (list) all(); else wait(); return; }
    if (!data) { wait(); return; }
    if (tab === 'dxcc') {
      const used = BANDS.map(b => b[0]).filter(b => data.dxcc.some(d => d.bands[b])), conf = data.dxcc.filter(d => Object.values(d.bands).includes('C')).length;
      body.replaceChildren(summary(data.dxcc.length, conf, 340), data.dxcc.length ? h('div', { class: 'card', style: 'overflow:auto;max-height:calc(100vh - 330px);padding:0 12px 12px' }, h('table', { class: 'matrix' },
        h('thead', null, h('tr', null, h('th', null, t('Paese')), used.map(b => h('th', null, b)))), h('tbody', null, data.dxcc.map(d => h('tr', null, h('td', null, d.country), used.map(b => h('td', null, d.bands[b] ? h('span', { class: d.bands[b] === 'C' ? 'cell-c' : 'cell-w' }, d.bands[b]) : '')))))))
        : h('div', { class: 'empty' }, h('b', null, 'Nessun paese collegato'), 'La matrice si riempie man mano che aggiungi QSO.'));
    } else {
      const [o, keys, title] = tab === 'waz' ? [data.waz, Array.from({ length: 40 }, (_, i) => String(i + 1)), 'Zona CQ '] : [data.was, US_STATES, ''];
      body.replaceChildren(summary(keys.filter(k => o[k]).length, keys.filter(k => o[k] === 'C').length, keys.length), h('div', { class: 'card' }, h('div', { class: 'zones' }, keys.map(k => h('div', { class: o[k] === 'C' ? 'c' : o[k] ? 'w' : '', title: title + k }, k))),
        tab === 'was' ? h('div', { class: 'hint', style: 'margin-top:10px' }, 'Lo stato viene letto dal campo STATE del QSO (arriva da LoTW, QRZ.com o dall\'ADIF importato).') : null));
    }
  }
  const load = () => { call('awards').then(r => { if (!dead) { data = r; if (tab !== 'all' && tab !== 'one') draw(); } }).catch(fail); call('award.list').then(r => { if (!dead) { list = r; if (tab === 'all') draw(); } }).catch(fail); };
  draw(); load(); const off = on('log.changed', load);
  return () => { dead = true; off(); };
}
