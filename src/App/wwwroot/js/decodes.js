import { S, store, call, on, h, t, esc, bandBadge, fmtTime, nav, toast } from './core.js';
import { flag } from './flags.js';
import { callStation } from './callstation.js';
import { spotDialog } from './station.js';

let hideWorked = false;
/** Stazioni cercate: nominativi interi, prefissi o locatori separati da virgola o spazio. */
const wantedList = () => ((S.tx && S.tx.settings.wanted) || '').toUpperCase().split(/[\s,;]+/).filter(Boolean);
const isWanted = (d, l) => l.some(w => (d.call || '').startsWith(w) || (w.length === 4 && d.grid === w));

function rowClass(d) {
  if (d.newDxcc) return 'd-newdxcc';
  if (d.newBand) return 'd-newband';
  if (d.newGrid) return 'd-newgrid';
  if (d.workedBand) return 'd-worked';
  return '';
}

/** Che cosa c'è di nuovo nella stazione rispetto al log. */
function flags(d) {
  const b = [];
  if (d.dxp) b.push(`<span class="badge err" title="DXpedition o stazione speciale in corso${d.end ? ', fino al ' + d.end.slice(6) + '/' + d.end.slice(4, 6) : ''}">On Air</span>`);
  if (d.contest) b.push(`<span class="badge test" title="Stazione in contest${d.contests ? ': ' + esc(d.contests) : ''}">In contest</span>`);
  if (d.newDxcc) b.push('<span class="badge new" title="Paese mai collegato">Nuovo paese</span>');
  else if (d.newBand) b.push('<span class="badge warn" title="Paese mai collegato su questa banda">Nuova banda</span>');
  if (d.newGrid) b.push('<span class="badge info" title="Locatore mai collegato">Nuovo loc.</span>');
  if (d.workedBand) b.push('<span class="badge" title="Stazione già collegata su questa banda">Già a log</span>');
  return b.join(' ');
}

/** Elenco dei messaggi ricevuti, dentro la pagina Ricevitore. */
export default function (view) {
  let cqOnly = false, raf = 0;
  const list = h('div', { class: 'vscroll declist' });
  const status = h('span', { class: 'muted' });
  const cq = h('input', { type: 'checkbox', onchange: () => { cqOnly = cq.checked; draw(); } });

  const hw = h('input', { type: 'checkbox', onchange: () => { hideWorked = hw.checked; draw(); } }); hw.checked = hideWorked;
  const save = a => call('tx.set', a).then(r => { S.tx = r; draw(); }).catch(e => toast(e.message, 'error'));
  const wanted = h('input', { class: 'mono', style: 'width:120px', placeholder: 'es. 3Y, VK0', value: S.tx ? S.tx.settings.wanted : '', onchange: () => save({ wanted: wanted.value.trim() }) });
  const wo = h('input', { type: 'checkbox', onchange: () => save({ wantedOnly: wo.checked }) }); wo.checked = !!(S.tx && S.tx.settings.wantedOnly);

  view.append(
    h('div', { class: 'toolbar' },
      h('label', { class: 'chk' }, cq, t('Solo CQ')),
      h('label', { class: 'chk', title: 'Nasconde le stazioni già collegate su questa banda' }, hw, 'Solo nuovi'),
      h('label', { class: 'chk', title: 'Nominativi, prefissi o locatori da evidenziare, separati da virgola' }, 'Cercati', wanted),
      h('label', { class: 'chk' }, wo, 'Solo questi'),
      h('button', { onclick: async () => { await call('decodes.clear'); store.decodes.length = 0; draw(); } }, 'Svuota'),
      h('div', { class: 'legend' },
        h('span', null, h('i', { style: 'background:var(--new)' }), 'Paese nuovo'), h('span', null, h('i', { style: 'background:var(--warn)' }), 'Banda nuova'),
        h('span', null, h('i', { style: 'background:var(--info)' }), 'Locatore nuovo'), h('span', null, h('i', { style: 'background:var(--muted)' }), 'Già collegato')),
      h('span', { class: 'right' }, status)),
    h('div', { class: 'thead' },
      ...[['UTC'], ['dB'], ['DT', 'c-dt'], ['Hz'], [t('Banda'), 'c-band'], ['Messaggio'], [t('Paese'), 'c-land'], ['Novità'], ['']].map(([x, c]) => h('span', { class: c }, x))),
    list);

  function draw() {
    raf = 0; view.classList.toggle('withspot', !!S.settings.spot && S.settings.spot.via !== 'none'); const wl = wantedList(), only = wl.length && S.tx.settings.wantedOnly;
    const items = store.decodes.filter(d => (!cqOnly || d.cq) && (!hideWorked || !d.workedBand) && (!only || isWanted(d, wl))).slice(-400); const ui = S.settings.ui || {}, spot = S.settings.spot && S.settings.spot.via !== 'none';
    if (!ui.newestBottom) items.reverse();
    const stick = list.scrollHeight - list.scrollTop - list.clientHeight < 60;
    status.textContent = S.own.alive ? items.length === 1 ? '1 decodifica' : `${items.length} decodifiche` : 'Ricevitore fermo';
    if (!items.length) {
      list.innerHTML = '<div class="empty"><b>Nessuna decodifica ricevuta</b>Premi «Avvia la ricezione».</div>';
      return;
    }
    // una riga di separazione per ogni intervallo di ricezione: ora, banda e numero di messaggi
    let last = ''; const count = {}; for (const d of items) { const k = d.time + d.band; count[k] = (count[k] || 0) + 1; }
    const gap = d => { const k = d.time + d.band; if (ui.sep === false || k === last) return ''; last = k; return `<div class="gap"><b>${fmtTime(d.time)}:${d.time.slice(4, 6)}</b><span>${esc(d.band)} ${esc(d.mode.length > 1 ? d.mode : '')}</span><i></i><span>${count[k] === 1 ? '1 messaggio' : count[k] + ' messaggi'}</span></div>`; };
    const land = d => ui.country === 'none' ? '' : ui.country === 'prefix' ? esc(d.prefix || '') : flag(d.dxcc, d.country) + esc(d.country);
    list.innerHTML = items.map(d => gap(d) + `<div class="trow ${rowClass(d)}${wl.length && isWanted(d, wl) ? ' wanted' : ''}${d.call ? ' callable' : ''}" ${d.call ? `title="${!(S.tx && S.tx.ready) ? 'Doppio clic: prepara il QSO' : 'Doppio clic: chiama ' + esc(d.call)}"` : ''} data-id="${d.id || ''}" data-mode="${esc(d.mode)}" data-df="${d.df}" data-snr="${d.snr}" data-call="${esc(d.call)}" data-grid="${esc(d.grid)}" data-band="${esc(d.band)}">
      <span class="utc">${fmtTime(d.time)}:${d.time.slice(4, 6)}</span><span class="mono">${d.snr > 0 ? '+' : ''}${d.snr}</span><span class="mono c-dt">${d.dt.toFixed(1)}</span>
      <span class="mono">${d.df}</span><span class="c-band">${bandBadge(d.band)}</span><span class="mono">${d.cq ? '<b>' + esc(d.message) + '</b>' : esc(d.message)}</span>
      <span title="${esc(d.country)}">${land(d)}</span><span>${flags(d)}</span><span>${d.call && spot ? '<button class="act spot" title="Segnala questa stazione">Spot</button>' : ''}</span></div>`).join('');
    if (ui.newestBottom && stick) list.scrollTop = list.scrollHeight;
  }
  const schedule = () => { if (!raf) raf = requestAnimationFrame(draw); };
  // I messaggi nuovi spostano le righe: il doppio clic vale per la riga premuta al primo clic
  const modeOf = m => ['FT8', 'FT4', 'FT2'].includes(m) ? m : m === '+' ? 'FT4' : 'FT8';
  // frequenza reale: quella della radio più la nota audio
  const freqOf = row => S.own.band === row.band ? (S.own.dialMHz + row.df / 1e6).toFixed(4) : undefined;
  const enter = row => nav('entry', { call: row.call, grid: row.grid, band: row.band, mode: modeOf(row.mode), freq: freqOf(row) });
  let first = null;
  list.addEventListener('click', e => {
    const r = e.target.closest('.trow');
    if (!r || !r.dataset.call) return;
    const row = { ...r.dataset };
    if (e.target.closest('.spot')) { const f = freqOf(row); if (f) spotDialog({ call: row.call, mode: modeOf(row.mode), snr: +row.snr, khz: (f * 1000).toFixed(1) }); else toast('La frequenza di questa decodifica non è più nota', 'warn'); return; }
    if (e.detail === 1 || !first) first = row;
    // senza la trasmissione configurata le stazioni non si possono chiamare: si prepara il QSO
    if (e.detail === 2 && !(S.tx && S.tx.ready)) { enter(first); first = null; return; }
    if (e.detail === 2) { callStation({ id: first.id, call: first.call }); first = null; }
  });

  const offs = [on('decode', schedule), on('own', schedule)];
  draw(); list.scrollTop = S.settings.ui && S.settings.ui.newestBottom ? list.scrollHeight : 0; document.addEventListener('tx-changed', schedule);
  return () => { offs.forEach(f => f()); document.removeEventListener('tx-changed', schedule); };
}
