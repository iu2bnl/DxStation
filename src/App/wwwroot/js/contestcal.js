// Calendario dei contest: mese in griglia ed elenco dei prossimi dodici mesi.
import { call, on, h, toast, select } from './core.js';
import { MONTHS, WEEK, ymd, p2, dateOf, ext, remember, store2 } from './dxcommon.js';

const REG = [['Italia', '#34d399'], ['Europa', '#60a5fa'], ['Mondo', '#f5a623'], ['Altro', '#94a3b8']];
export default function (view) {
  const f = remember('contest', { reg: [0, 1, 2, 3], mode: '', band: '', q: '' }); let data = null, day = '', dead = false, at = dateOf(ymd(new Date())); at.setUTCDate(1);
  const cal = h('div', { class: 'card' }), list = h('div', { class: 'card' }), save = () => { store2('contest', f); draw(); };
  const regs = REG.map(([n, c], i) => { const b = h('button', { class: 'small chip', style: `--c:${c}`, onclick: () => { f.reg = f.reg.includes(i) ? f.reg.filter(x => x !== i) : [...f.reg, i]; b.classList.toggle('active', f.reg.includes(i)); save(); } }, n); b.classList.toggle('active', f.reg.includes(i)); return b; });
  const fm = select([['', 'Tutti i modi'], 'CW', 'SSB', 'RTTY', ['Digi', 'Digitali']], f.mode, { onchange: () => { f.mode = fm.value; save(); } });
  const fb = select([['', 'Tutte le bande'], ['HF', 'HF'], ['VHF', 'VHF e oltre']], f.band, { onchange: () => { f.band = fb.value; save(); } });
  const q = h('input', { type: 'search', placeholder: 'Cerca un contest', value: f.q, oninput: () => { f.q = q.value.trim(); save(); } });
  const note = h('span', { class: 'hint' });
  const D = ts => new Date(ts * 1000), key = ts => ymd(D(ts)), hm = d => `${p2(d.getUTCHours())}:${p2(d.getUTCMinutes())}`;
  const last = e => key(e.end - 1); // un contest che finisce a mezzanotte non occupa il giorno dopo
  const vhf = e => /VHF|UHF|SHF|\b(6|4|2) ?m\b|50 ?MHz|144|432|70 ?cm|1\.?2 ?GHz|microwave|microonde/i.test(e.bands + ' ' + e.name);
  const digi = e => /RTTY|FT8|FT4|PSK|DIG|JT|WSJT/i.test(e.modes);
  const ok = e => f.reg.includes(e.region) && (!f.mode || (f.mode === 'Digi' ? digi(e) : new RegExp(f.mode, 'i').test(e.modes) || /MIX|ALL|tutti/i.test(e.modes) || !e.modes)) && (!f.band || (f.band === 'VHF') === vhf(e)) && (!f.q || e.name.toUpperCase().includes(f.q.toUpperCase()));
  function draw() {
    if (!data) return; const items = data.items.filter(ok), today = ymd(new Date()), now = Date.now() / 1000;
    const s = new Date(at); s.setUTCDate(1 - (s.getUTCDay() + 6) % 7); const cells = [];
    for (let i = 0; i < 42; i++) {
      const d = new Date(s); d.setUTCDate(s.getUTCDate() + i); const k = ymd(d), l = items.filter(e => key(e.start) <= k && last(e) >= k);
      cells.push(h('button', { class: 'day' + (d.getUTCMonth() !== at.getUTCMonth() ? ' out' : '') + (k === today ? ' today' : '') + (k === day ? ' on' : ''), onclick: () => { day = day === k ? '' : k; draw(); } }, h('b', null, d.getUTCDate()),
        l.slice(0, 4).map(e => h('i', { style: `--c:${REG[e.region][1]}`, title: e.name }, e.name)), l.length > 4 ? h('small', null, `+${l.length - 4}`) : null));
    }
    const move = async n => { at = new Date(Date.UTC(at.getUTCFullYear(), at.getUTCMonth() + n, 1)); day = ''; await load(); };
    cal.replaceChildren(h('div', { class: 'row calhead' }, h('button', { class: 'small', title: 'Mese precedente', onclick: () => move(-1) }, '◀'), h('b', null, `${MONTHS[at.getUTCMonth()]} ${at.getUTCFullYear()}`), h('button', { class: 'small', title: 'Mese successivo', onclick: () => move(1) }, '▶'),
      h('button', { class: 'small ghost', onclick: () => { at = dateOf(today); at.setUTCDate(1); day = ''; load(); } }, 'Oggi'), h('span', { class: 'right row' }, regs, fm, fb, q)), h('div', { class: 'cal' }, WEEK.map(x => h('small', null, x)), cells));
    const rows = items.filter(e => day ? key(e.start) <= day && last(e) >= day : e.end > now); let m = '';
    const when = e => { const a = D(e.start), b = D(e.end); return `${p2(a.getUTCDate())}/${p2(a.getUTCMonth() + 1)} ${hm(a)} – ${key(e.start) === last(e) ? '' : `${p2(b.getUTCDate())}/${p2(b.getUTCMonth() + 1)} `}${hm(b) === '00:00' ? '24:00' : hm(b)}`; };
    list.replaceChildren(h('div', { class: 'row', style: 'margin-bottom:8px' }, h('h2', { style: 'margin:0' }, day ? `Contest del ${day.slice(6)}/${day.slice(4, 6)}/${day.slice(0, 4)}` : 'Prossimi contest'), h('span', { class: 'muted' }, `${rows.length} voci · orari UTC`), day ? h('button', { class: 'small ghost', onclick: () => { day = ''; draw(); } }, 'Mostra tutti') : null),
      rows.length ? h('table', { class: 'simple' }, h('thead', null, h('tr', null, ['Quando', 'Contest', 'Area', 'Modi', 'Bande', ''].map(x => h('th', null, x)))), h('tbody', null, rows.slice(0, 500).map(e => {
        const k = key(e.start).slice(0, 6), head = !day && k !== m ? h('tr', { class: 'mrow' }, h('td', { colspan: 6 }, `${MONTHS[+k.slice(4) - 1]} ${k.slice(0, 4)}`)) : null; m = k;
        return [head, h('tr', null, h('td', { class: 'mono' }, when(e)), h('td', null, h('b', null, e.name)), h('td', null, h('i', { class: 'cdot', style: 'background:' + REG[e.region][1] }), REG[e.region][0]), h('td', null, e.modes), h('td', null, e.bands),
          h('td', null, e.start <= now && e.end > now ? h('span', { class: 'badge err' }, 'In corso') : null, ' ', e.url ? ext(e.url, 'Regolamento') : null))];
      }))) : h('div', { class: 'empty' }, 'Nessun contest con questi filtri.'));
    note.textContent = data.fetched ? `Orari della settimana dal WA7BNM Contest Calendar, aggiornati alle ${hm(D(data.fetched))} UTC` : 'Date calcolate dalle regole dei contest: controlla sempre il regolamento';
  }
  async function load() {
    const t0 = dateOf(ymd(new Date())), first = new Date(Math.min(at, t0)); first.setUTCDate(first.getUTCDate() - 8); const end = new Date(Math.max(Date.UTC(at.getUTCFullYear(), at.getUTCMonth() + 2, 1), Date.UTC(t0.getUTCFullYear() + 1, t0.getUTCMonth(), 1)));
    try { const r = await call('contest.list', { from: ymd(first), to: ymd(end) }); if (!dead) { data = r; draw(); } } catch (e) { toast(e.message, 'error'); }
  }
  view.append(h('div', { class: 'grid' }, cal, list, note)); const off = on('contest.changed', load); load();
  return () => { dead = true; off(); };
}
