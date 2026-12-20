// Mappe dei diplomi (contee, prefetture, province, riferimenti) e CQ DX Marathon.
import { call, on, h, toast, select } from './core.js';
import { frame, it, remember, store2 } from './dxcommon.js';

const MAPS = [['us', 'Contee USA', 'counties.html', 'countyUpdate'], ['it', 'Province italiane', 'regions.html?set=it', 'regionUpdate'], ['jp', 'Prefetture giapponesi', 'regions.html?set=jp', 'regionUpdate'], ['cn', 'Province cinesi', 'regions.html?set=cn', 'regionUpdate'], ['refs', 'Isole, fari, laghi, vette e parchi', 'refs.html', 'refsUpdate']];
export default function (view, params) {
  view.classList.add('flush'); const f = remember('awardmap', { set: 'us' }); if (params && params.set) f.set = params.set;
  const tabs = h('div', { class: 'toolbar tabs', style: 'margin:0' }), box = h('div', { class: 'framebox' }); let fr = null, fn = '';
  const push = w => call('award.map', { set: f.set }).then(d => w[fn] && w[fn](d)).catch(e => toast(e.message, 'error'));
  function open(id) {
    f.set = id; store2('awardmap', f); const m = MAPS.find(x => x[0] === id) || MAPS[0]; fn = m[3]; fr = frame(m[2], push); box.replaceChildren(fr);
    tabs.replaceChildren(...MAPS.map(x => h('button', { class: x[0] === m[0] ? 'active' : '', onclick: () => open(x[0]) }, x[1])));
  }
  view.append(tabs, box); open(f.set);
  const offs = [on('qso.added', () => fr.run(push)), on('log.changed', () => fr.run(push))]; return () => offs.forEach(x => x());
}

export function marathon(view) {
  let year = String(new Date().getUTCFullYear()), dead = false; const box = h('div');
  const load = () => call('award.marathon', { year }).then(d => {
    if (dead) return; year = d.year; const zones = new Map(d.zones.map(z => [z.zone, z.qso])), tip = q => `${q.call} · ${it(q.date)} · ${q.band} ${q.mode}`;
    box.replaceChildren(h('div', { class: 'row', style: 'margin-bottom:14px' }, d.years.length ? select(d.years, d.year, { onchange: e => { year = e.target.value; load(); } }) : null,
      ...[[d.countries.length + d.zones.length, 'Punteggio'], [d.countries.length, 'Paesi'], [`${d.zones.length}/40`, 'Zone CQ']].map(([n, l]) => h('div', { class: 'card tile', style: 'min-width:150px' }, h('div', { class: 'num' }, n), h('div', { class: 'lbl' }, l))),
      h('div', { class: 'hint', style: 'max-width:420px' }, 'Nell\'anno ogni paese e ogni zona CQ vale un punto, una volta sola, su qualsiasi banda e modo. I paesi della lista WAE contano a parte.')),
      h('div', { class: 'card', style: 'margin-bottom:14px' }, h('h2', null, 'Zone CQ'), h('div', { class: 'zones' }, Array.from({ length: 40 }, (_, i) => h('div', { class: zones.has(i + 1) ? 'c' : '', title: zones.has(i + 1) ? tip(zones.get(i + 1)) : 'Da collegare' }, i + 1)))),
      h('div', { class: 'card' }, h('h2', null, 'Paesi'), d.countries.length ? h('div', { class: 'reflist' }, d.countries.map(c => h('span', { class: 'cell-c', title: tip(c.qso) }, c.name))) : h('div', { class: 'muted' }, 'Nessun QSO in questo anno.')));
  }).catch(e => toast(e.message, 'error'));
  view.append(box); load(); const off = on('log.changed', load); return () => { dead = true; off(); };
}
