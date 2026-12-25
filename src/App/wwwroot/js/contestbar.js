// Contest in fonia e CW dalla pagina SSB-CW: numero progressivo, controllo dei doppi e scambio per i tasti F.
import { S, call, on, h, nav } from './core.js';

// testi F1-F12 da contest: {NR} è il numero progressivo, {EXCH} la parte fissa, {SENT} lo scambio completo
export const CMACROS = [
  ['CQ TEST', 'CQ TEST {MYCALL} {MYCALL} TEST'], ['SCAMBIO', '{CALL} 5NN {SENT}'], ['TU', 'TU {MYCALL}'], ['MY CALL', '{MYCALL}'], ['HIS CALL', '{CALL}'], ['NR', '{SENT} {SENT}'],
  ['?', '?'], ['AGN', 'AGN'], ['NR?', 'NR?'], ['CALL?', 'CL?'], ['5NN + SCAMBIO', '5NN {SENT}'], ['QRL?', 'QRL?'],
];
export const contestMacros = () => { const c = S.settings.contest || {}; return CMACROS.map((m, i) => c.macros && c.macros[i] || m); };

/** Valori per i testi F1-F12, dallo stato del contest. */
export const contestVars = (st, cw) => {
  const cut = st.settings && st.settings.cut, nr = nrText(st.next, cw, cut), ex = st.exch || '';
  return { NR: nr, EXCH: ex, SENT: [st.serial && nr, cw && cut && /^\d+$/.test(ex) ? ex.replace(/0/g, 'T').replace(/9/g, 'N') : ex].filter(Boolean).join(' ') };
};

/** Numero da inviare: tre cifre, e in CW, se scelto, le cifre tagliate (0 = T, 9 = N). */
export const nrText = (n, cw, cut) => { const s = String(n).padStart(3, '0'); return cw && cut ? s.replace(/0/g, 'T').replace(/9/g, 'N') : s; };

export function contestBar(qso) {
  let st = { on: false, next: 1, dupe: false, count: 0, settings: S.settings.contest || {} }, seq = 0, dead = false;
  const rcv = h('input', { class: 'mono crcv', placeholder: 'es. 001 o MI', maxlength: '20', spellcheck: 'false', autocomplete: 'off',
    onkeydown: e => { if (e.key === 'Enter') { e.preventDefault(); qso.save(); } if (e.key === 'Escape') { rcv.value = ''; } } });
  const name = h('b'), nr = h('b', { class: 'mono cnr' }), count = h('span', { class: 'muted' }), dupe = h('span', { class: 'badge err hidden' }, 'DOPPIO');
  const bar = h('div', { class: 'cbar hidden' }, h('span', { class: 'lab' }, 'Contest'), name, h('span', { class: 'lab' }, 'Inviato'), nr, h('span', { class: 'lab' }, 'Ricevuto'), rcv, dupe, count);
  const btn = h('button', { class: 'small', title: 'Apre la pagina Contest: scelta del contest, punteggio e moltiplicatori', onclick: () => nav('contest') }, 'Contest');

  function draw() {
    const s = st.settings || {}; bar.classList.toggle('hidden', !st.on); btn.classList.toggle('on', !!st.on);
    name.textContent = s.name || ''; nr.textContent = contestVars(st, false).SENT || '—';
    count.textContent = st.count === 1 ? '1 QSO nel contest' : `${st.count} QSO nel contest`; dupe.classList.toggle('hidden', !st.dupe);
    dupe.title = st.dupe ? 'Questo nominativo è già a log nel contest, su questa banda e in questo modo' : '';
  }
  async function refresh() {
    const v = qso.values(), my = ++seq;
    try { const r = await call('contest.state', { call: v.call, band: v.band, mode: v.mode }); if (my === seq && !dead) { st = r; S.settings.contest = r.settings; draw(); } } catch { }
  }
  const offs = [on('contest', refresh), on('qso.added', refresh), on('log.changed', refresh)];
  refresh();
  return {
    el: bar, btn, refresh, get: () => st,
    /** Campi del contest da aggiungere al QSO che si salva. */
    fill(q) {
      if (!st.on) return; const s = st.settings || {}, r = rcv.value.trim().toUpperCase();
      q.contest_id = s.name; if (st.serial) q.stx = String(st.next); if (st.exch) q.stx_string = st.exch;
      if (r) { if (st.serial && /^\d+$/.test(r)) q.srx = String(+r); else q.srx_string = r; }
    },
    saved() { rcv.value = ''; refresh(); },
    vars: cw => contestVars(st, cw),
    close() { dead = true; offs.forEach(f => f()); },
  };
}
