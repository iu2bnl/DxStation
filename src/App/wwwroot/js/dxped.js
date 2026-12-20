// DXpedition: attive ora, pianificate (calendario ed elenco) e mappa.
import { S, call, on, h, esc, toast, num, dist, select, nav } from './core.js';
import { callPill } from './flags.js';
import { CONT, contName, contColor, it, ymd, dateOf, daysTo, left, MONTHS, WEEK, logText, sidePanel, frame, isDark, clock, remember, store2 } from './dxcommon.js';

function loader(view, draw) {
  let data = null, dead = false, timer = 0;
  const src = h('span', { class: 'sources' }), btn = h('button', { onclick: async () => { btn.disabled = true; try { data = await call('dx.refresh'); go(); } catch (e) { toast(e.message, 'warn'); } btn.disabled = false; } }, 'Aggiorna elenchi');
  const go = () => {
    if (dead || !data) return;
    src.replaceChildren(...(data.busy ? ['Aggiornamento in corso…'] : data.sources.map(s => h('span', { title: (s.error ? s.error + ' · ' : '') + (s.at ? 'aggiornata alle ' + clock(s.at) + ' UTC' : 'mai scaricata') }, h('i', { class: 'dot ' + (s.ok ? 'ok' : s.cache ? 'warn' : 'err') }), `${s.name} ${s.count}`))));
    draw(data);
  };
  const load = () => call('dx.list').then(r => { data = r; go(); }).catch(e => toast(e.message, 'error'));
  const offs = [on('dx.changed', () => { clearTimeout(timer); timer = setTimeout(load, 300); }), on('dx.busy', b => { if (data) { data.busy = b; if (b) go(); } })];
  load();
  return { src, btn, load, dispose() { dead = true; clearTimeout(timer); offs.forEach(f => f()); } };
}
const none = d => h('div', { class: 'empty' }, h('b', null, 'Nessuna DXpedition in elenco'), d.enabled ? 'Gli elenchi si scaricano da internet: riprova fra poco con «Aggiorna elenchi».' : 'Gli elenchi sono disattivati nelle Impostazioni, scheda DX e avvisi.');
const period = d => d.start || d.end ? `${it(d.start).slice(0, 5)} – ${it(d.end).slice(0, 5)}` : 'da definire';
function table(items, side, cols, body, onPick) {
  let sel = null;
  const el = h('div', { class: 'vscroll' }); el.innerHTML = items.map((d, i) => `<div class="trow callable" data-i="${i}" style="grid-template-columns:${cols}">${body(d)}</div>`).join('');
  el.onclick = e => { const r = e.target.closest('.trow'); if (!r) return; if (sel) sel.classList.remove('sel'); sel = r; r.classList.add('sel'); const d = items[r.dataset.i]; side.show({ call: d.call, dx: d }); if (onPick) onPick(d); };
  return el;
}
const marks = d => `${callPill(d.call, d.dxcc, d.entity)}${d.fav ? ' <b class="star">★</b>' : ''}`;
const badge = d => d.onair ? '<span class="badge err">On air</span>' : d.newDxcc && d.dxcc ? '<span class="badge new">Nuovo paese</span>' : d.fresh ? '<span class="badge info">Appena annunciata</span>' : '';

export function active(view) {
  view.classList.add('flush');
  const COLS = '146px minmax(84px,1fr) 92px 84px minmax(70px,.9fr) minmax(70px,.9fr) minmax(56px,.6fr) 122px 112px', side = sidePanel(), box = h('div', { class: 'logmain' }), n = h('span', { class: 'muted' });
  const L = loader(view, d => {
    const items = d.items.filter(x => x.status === 'active').sort((a, b) => b.onair - a.onair || (a.end || '9').localeCompare(b.end || '9'));
    n.textContent = `${items.length} attive · ${items.filter(x => x.onair).length} in aria`; const keep = box.querySelector('.vscroll'), top = keep ? keep.scrollTop : 0;
    const tb = items.length ? table(items, side, COLS, x => `<span>${marks(x)}</span><span>${esc(x.entity)}</span><span>${period(x)}</span><span>${esc(left(x.end))}</span><span title="${esc(x.bands)}">${esc([x.bands, x.modes].filter(Boolean).join(' · '))}</span><span>${logText(x.log)}</span><span title="${esc(x.qsl)}">${esc(x.qsl)}</span><span>${x.km != null ? dist(x.km) + ' · ' + x.az + '°' : ''}</span><span>${badge(x)}</span>`) : none(d);
    box.replaceChildren(h('div', { class: 'thead', style: `grid-template-columns:${COLS}` }, ['DX', 'Paese', 'Periodo', 'Termina', 'Bande e modi', 'Nel tuo log', 'QSL', 'Distanza', ''].map(x => h('span', null, x))), tb); tb.scrollTop = top;
  });
  view.append(h('div', { class: 'toolbar' }, n, h('span', { class: 'right row' }, L.src, L.btn)), h('div', { class: 'logbody' }, box, side.el));
  return L.dispose;
}

export function planned(view) {
  const f = remember('planned', { cont: '', q: '' }); let day = '', month = '', data = null, at = dateOf(ymd(new Date())); at.setUTCDate(1);
  const side = sidePanel(), cal = h('div', { class: 'card' }), list = h('div', { class: 'card dxlist' });
  const fc = select([['', 'Tutti i continenti'], ...Object.entries(CONT).map(([k, v]) => [k, v[0]])], f.cont, { onchange: () => { f.cont = fc.value; store2('planned', f); draw(); } });
  const fq = h('input', { type: 'search', placeholder: 'Nominativo o paese', value: f.q, oninput: () => { f.q = fq.value.trim(); store2('planned', f); draw(); } });
  const fm = select([['', 'Tutti i mesi']], '', { onchange: () => { month = fm.value; day = ''; draw(); } });
  const ok = d => (!f.cont || d.cont === f.cont) && (!f.q || (d.call + ' ' + d.entity).toUpperCase().includes(f.q.toUpperCase()));
  const covers = (d, a, b) => (d.start || d.end) && (d.start || d.end) <= b && (d.end || d.start) >= a;
  function draw() {
    if (!data) return; const all = data.items.filter(d => d.status !== 'ended' && ok(d)), today = ymd(new Date());
    // calendario: sei settimane dal lunedì della settimana del giorno 1
    const s = new Date(at); s.setUTCDate(1 - (s.getUTCDay() + 6) % 7); const cells = [];
    for (let i = 0; i < 42; i++) {
      const d = new Date(s); d.setUTCDate(s.getUTCDate() + i); const k = ymd(d), l = all.filter(x => covers(x, k, k)).sort((a, b) => (b.start === k) - (a.start === k) || b.fav - a.fav || (a.start || '').localeCompare(b.start || ''));
      cells.push(h('button', { class: 'day' + (d.getUTCMonth() !== at.getUTCMonth() ? ' out' : '') + (k === today ? ' today' : '') + (k === day ? ' on' : ''), onclick: () => { day = day === k ? '' : k; draw(); } }, h('b', null, d.getUTCDate()),
        l.slice(0, 4).map(x => h('i', { style: `--c:${contColor(x.cont)}`, title: `${x.call} · ${x.entity}` }, x.call)), l.length > 4 ? h('small', null, `+${l.length - 4}`) : null));
    }
    const move = n => { at = new Date(Date.UTC(at.getUTCFullYear(), at.getUTCMonth() + n, 1)); draw(); };
    cal.replaceChildren(h('div', { class: 'row calhead' }, h('button', { class: 'small', title: 'Mese precedente', onclick: () => move(-1) }, '◀'), h('b', null, `${MONTHS[at.getUTCMonth()]} ${at.getUTCFullYear()}`), h('button', { class: 'small', title: 'Mese successivo', onclick: () => move(1) }, '▶'),
      h('button', { class: 'small ghost', onclick: () => { at = dateOf(today); at.setUTCDate(1); day = today; draw(); } }, 'Oggi'),
      h('span', { class: 'legend right' }, Object.entries(CONT).map(([k, v]) => h('span', null, h('i', { style: 'background:' + v[1] }), v[0])))), h('div', { class: 'cal' }, WEEK.map(x => h('small', null, x)), cells));
    const months = [...new Set(all.filter(d => d.start && d.status === 'planned').map(d => d.start.slice(0, 6)))].sort();
    fm.replaceChildren(h('option', { value: '' }, 'Tutti i mesi'), ...months.map(m => h('option', { value: m }, `${MONTHS[+m.slice(4) - 1]} ${m.slice(0, 4)}`))); if (!months.includes(month)) month = ''; fm.value = month;
    const items = (day ? all.filter(d => covers(d, day, day)) : all.filter(d => d.status !== 'active' && (!month || (d.start || '').startsWith(month)))).sort((a, b) => (a.start || '99').localeCompare(b.start || '99') || a.call.localeCompare(b.call));
    const COLS = '158px minmax(100px,1fr) 104px 100px minmax(80px,1fr) minmax(80px,.9fr) 124px';
    list.replaceChildren(h('div', { class: 'row', style: 'margin-bottom:8px' }, h('h2', { style: 'margin:0' }, day ? `In programma il ${it(day)}` : 'Prossime DXpedition'), h('span', { class: 'muted' }, `${items.length} voci`), day ? h('button', { class: 'small ghost', onclick: () => { day = ''; draw(); } }, 'Mostra tutte') : null, h('span', { class: 'right row' }, fm, fc, fq)),
      h('div', { class: 'thead', style: `grid-template-columns:${COLS}` }, ['DX', 'Paese', 'Periodo', 'Inizia', 'Bande e modi', 'Nel tuo log', ''].map(x => h('span', null, x))),
      items.length ? table(items, side, COLS, x => `<span>${marks(x)}</span><span><i class="cdot" style="background:${contColor(x.cont)}"></i>${esc(x.entity)}</span><span>${period(x)}</span><span>${x.start ? (daysTo(x.start) > 0 ? (daysTo(x.start) === 1 ? 'domani' : 'tra ' + daysTo(x.start) + ' giorni') : 'in corso') : ''}</span><span>${esc([x.bands, x.modes].filter(Boolean).join(' · '))}</span><span>${logText(x.log)}</span><span>${badge(x)}</span>`)
        : data.items.length ? h('div', { class: 'empty' }, 'Nessuna voce con questi filtri.') : none(data));
  }
  const L = loader(view, d => { data = d; draw(); });
  view.append(h('div', { class: 'row', style: 'margin-bottom:10px' }, h('span', { class: 'right row' }, L.src, L.btn)), h('div', { class: 'plan' }, h('div', { class: 'grid' }, cal, list), side.el));
  return L.dispose;
}

export function dxmap(view) {
  view.classList.add('flush'); let data = null;
  const push = w => {
    if (!data) return; const f = s => s ? it(s) : '?';
    w.dxUpdate({ dark: isDark(), home: data.home, items: data.items.filter(d => d.lat != null && (d.status === 'active' || d.status === 'planned')).map(d => ({ ...d, status: d.onair ? 'onair' : d.status, start: f(d.start), end: f(d.end), dist: d.km, sources: d.sources.join(', '), spots: d.spots.slice(0, 5).map(s => ({ t: clock(s.ts), f: s.freq.toFixed(1), m: s.mode, by: s.by, c: s.comment })) })) });
  };
  const fr = frame('map.html', w => push(w)), n = h('span', { class: 'muted' });
  const L = loader(view, d => { data = d; n.textContent = `${num(d.items.filter(x => x.status === 'active').length)} attive · ${num(d.items.filter(x => x.status === 'planned').length)} pianificate`; fr.run(push); });
  view.append(h('div', { class: 'toolbar' }, n, h('span', { class: 'right row' }, L.src, L.btn)), fr);
  return L.dispose;
}
